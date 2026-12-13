using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace LiftArena.IntegrationTests;

/// <summary>#120: spaces per location and class types (new Scheduling module): rules, permissions, archiving, isolation.</summary>
public class SchedulingFoundationTests(DatabaseFixture fixture)
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48];

    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rooms_and_facilities_are_added_per_location_and_slots_belong_only_to_booked_facilities()
    {
        var (gym, owner) = await OwnerAsync();
        var location = await LocationAsync(gym);
        var sauna = await ServiceAsync(owner, gym, "Sauna", "Facility", requiresBooking: true);
        var solarium = await ServiceAsync(owner, gym, "Solarium", "Facility");
        var spaces = $"/api/v1/gyms/{gym}/locations/{location}/spaces";

        var studio = await PostJsonAsync(owner, spaces, new { name = "Studio A", capacity = 16, slotMinutes = 45, slotCapacity = 4 });
        studio.GetProperty("slotMinutes").ValueKind.ShouldBe(JsonValueKind.Null, "a room for classes has no slots");
        var booked = await PostJsonAsync(owner, spaces, new { name = "Sauna", capacity = 6, serviceId = sauna, slotMinutes = 45, slotCapacity = 6 });
        booked.GetProperty("serviceName").GetString().ShouldBe("Sauna");
        booked.GetProperty("slotMinutes").GetInt32().ShouldBe(45);
        var walkIn = await PostJsonAsync(owner, spaces, new { name = "Solarium", capacity = 1, serviceId = solarium, slotMinutes = 30, slotCapacity = 1 });
        walkIn.GetProperty("slotCapacity").ValueKind.ShouldBe(JsonValueKind.Null, "walk-in: no slots");

        await ShouldRefuseAsync(owner.PostAsJsonAsync(spaces, new { name = "Sauna 2", capacity = 6, serviceId = sauna }, Ct), "scheduling.slot_minutes_invalid");
        await ShouldRefuseAsync(owner.PostAsJsonAsync(spaces, new { name = "Sauna 2", capacity = 6, serviceId = sauna, slotMinutes = 45, slotCapacity = 8 }, Ct), "scheduling.slot_capacity_invalid");
        var access = await ServiceAsync(owner, gym, "Gym access", "Access");
        await ShouldRefuseAsync(owner.PostAsJsonAsync(spaces, new { name = "Floor", capacity = 40, serviceId = access }, Ct), "scheduling.service_not_facility");
        await ShouldRefuseAsync(owner.PostAsJsonAsync(spaces, new { name = "Huge", capacity = 0 }, Ct), "scheduling.capacity_invalid");

        // Archived, not deleted; restored with isActive.
        var studioId = studio.GetProperty("id").GetGuid();
        (await owner.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/spaces/{studioId}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await owner.GetFromJsonAsync<JsonElement>(spaces, Ct)).EnumerateArray().Select(s => s.GetProperty("name").GetString()).ShouldBe(["Sauna", "Solarium"]);
        (await owner.GetFromJsonAsync<JsonElement>($"{spaces}?includeArchived=true", Ct)).GetArrayLength().ShouldBe(3);
        var restored = await owner.PutAsJsonAsync($"/api/v1/gyms/{gym}/spaces/{studioId}", new { name = "Studio A", capacity = 18, isActive = true }, Ct);
        var body = await restored.Content.ReadFromJsonAsync<JsonElement>(Ct);
        body.GetProperty("isActive").GetBoolean().ShouldBeTrue();
        body.GetProperty("capacity").GetInt32().ShouldBe(18);
    }

    [Fact]
    public async Task Managers_change_spaces_only_at_their_locations_and_everyone_else_only_reads()
    {
        var (gym, owner) = await OwnerAsync();
        var mine = await LocationAsync(gym);
        var other = await LocationAsync(gym);
        var otherSpace = (await PostJsonAsync(owner, $"/api/v1/gyms/{gym}/locations/{other}/spaces", new { name = "Pool", capacity = 20 })).GetProperty("id").GetGuid();
        var manager = await TestData.AddPersonAsync(Admin, gym, roles: ["Manager"]);
        await TestData.AssignLocationAsync(Admin, gym, manager.GymUserId, mine);
        var managerClient = fixture.Api.ClientFor(manager.UserId);

        await PostJsonAsync(managerClient, $"/api/v1/gyms/{gym}/locations/{mine}/spaces", new { name = "Studio", capacity = 12 });
        (await managerClient.PostAsJsonAsync($"/api/v1/gyms/{gym}/locations/{other}/spaces", new { name = "Studio", capacity = 12 }, Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        (await managerClient.PutAsJsonAsync($"/api/v1/gyms/{gym}/spaces/{otherSpace}", new { name = "Mine now", capacity = 12 }, Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        (await managerClient.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/spaces/{otherSpace}", UriKind.Relative), Ct))
            .ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");

        foreach (var role in new[] { "FrontDesk", "Trainer", "Member" })
        {
            var person = fixture.Api.ClientFor((await TestData.AddPersonAsync(Admin, gym, roles: [role])).UserId);
            (await person.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/locations/{other}/spaces", Ct)).GetArrayLength().ShouldBe(1);
            (await person.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/class-types", Ct)).GetArrayLength().ShouldBe(0);
            (await person.PostAsJsonAsync($"/api/v1/gyms/{gym}/locations/{other}/spaces", new { name = "X", capacity = 1 }, Ct))
                .ShouldBeProblem(HttpStatusCode.Forbidden, "common.forbidden");
        }

        await TestData.ExecuteAsync(Admin, "UPDATE tenancy.locations SET is_active = false WHERE id = $1", other);
        (await owner.PostAsJsonAsync($"/api/v1/gyms/{gym}/locations/{other}/spaces", new { name = "X", capacity = 1 }, Ct))
            .ShouldBeProblem(HttpStatusCode.NotFound, "scheduling.location_not_found");
    }

    [Fact]
    public async Task A_class_type_uses_a_class_service_and_its_defaults_must_make_sense()
    {
        var (gym, owner) = await OwnerAsync();
        var classes = await ServiceAsync(owner, gym, "Group classes", "Class");
        var access = await ServiceAsync(owner, gym, "Gym access", "Access");
        var url = $"/api/v1/gyms/{gym}/class-types";

        var spin = await PostJsonAsync(owner, url, Spin(classes));
        spin.GetProperty("serviceName").GetString().ShouldBe("Group classes");
        spin.GetProperty("color").GetString().ShouldBe("#3B82F6", "stored in capitals");
        spin.GetProperty("defaultMinParticipants").GetInt32().ShouldBe(5);
        spin.GetProperty("imageUrl").ValueKind.ShouldBe(JsonValueKind.Null);

        await ShouldRefuseAsync(owner.PostAsJsonAsync(url, Spin(access), Ct), "scheduling.service_not_class");
        await ShouldRefuseAsync(owner.PostAsJsonAsync(url, Spin(classes, minimum: 13), Ct), "scheduling.min_participants_invalid");
        await ShouldRefuseAsync(owner.PostAsJsonAsync(url, Spin(classes, color: "blue"), Ct), "scheduling.color_invalid");
        await ShouldRefuseAsync(owner.PostAsJsonAsync(url, Spin(classes, duration: 2), Ct), "scheduling.duration_invalid");

        var id = spin.GetProperty("id").GetGuid();
        (await owner.DeleteAsync(new Uri($"{url}/{id}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await owner.GetFromJsonAsync<JsonElement>(url, Ct)).GetArrayLength().ShouldBe(0);
        var restored = await (await owner.PutAsJsonAsync($"{url}/{id}", new
        {
            name = "Spin 45", serviceId = classes, color = "#3b82f6", defaultDurationMinutes = 45, defaultCapacity = 12, isActive = true,
        }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        restored.GetProperty("isActive").GetBoolean().ShouldBeTrue();
        restored.GetProperty("defaultMinParticipants").ValueKind.ShouldBe(JsonValueKind.Null, "no minimum: always runs");
    }

    [Fact]
    public async Task A_service_used_by_a_class_type_or_space_cant_be_archived()
    {
        var (gym, owner) = await OwnerAsync();
        var classes = await ServiceAsync(owner, gym, "Group classes", "Class");
        var sauna = await ServiceAsync(owner, gym, "Sauna", "Facility");
        var type = (await PostJsonAsync(owner, $"/api/v1/gyms/{gym}/class-types", Spin(classes))).GetProperty("id").GetGuid();
        var space = (await PostJsonAsync(owner, $"/api/v1/gyms/{gym}/locations/{await LocationAsync(gym)}/spaces", new { name = "Sauna", capacity = 6, serviceId = sauna }))
            .GetProperty("id").GetGuid();

        (await owner.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/services/{classes}", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "billing.service_in_schedule");
        (await owner.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/services/{sauna}", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "billing.service_in_schedule");

        await owner.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/class-types/{type}", UriKind.Relative), Ct);
        await owner.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/spaces/{space}", UriKind.Relative), Ct);
        (await owner.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/services/{classes}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await owner.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/services/{sauna}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Another_gyms_spaces_and_class_types_dont_exist_for_you()
    {
        var (gym, owner) = await OwnerAsync();
        var (otherGym, otherOwner) = await OwnerAsync();
        var otherLocation = await LocationAsync(otherGym);
        var classes = await ServiceAsync(otherOwner, otherGym, "Group classes", "Class");
        var space = (await PostJsonAsync(otherOwner, $"/api/v1/gyms/{otherGym}/locations/{otherLocation}/spaces", new { name = "Studio", capacity = 10 })).GetProperty("id").GetGuid();
        var type = (await PostJsonAsync(otherOwner, $"/api/v1/gyms/{otherGym}/class-types", Spin(classes))).GetProperty("id").GetGuid();

        // Through the own gym's routes: the other gym's rows are invisible (EF filter + RLS).
        (await owner.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/locations/{otherLocation}/spaces", Ct)).GetArrayLength().ShouldBe(0);
        (await owner.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/class-types", Ct)).GetArrayLength().ShouldBe(0);
        (await owner.PutAsJsonAsync($"/api/v1/gyms/{gym}/spaces/{space}", new { name = "Mine", capacity = 1 }, Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "scheduling.space_not_found");
        (await owner.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/class-types/{type}", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "scheduling.class_type_not_found");
        (await owner.PostAsJsonAsync($"/api/v1/gyms/{gym}/locations/{otherLocation}/spaces", new { name = "X", capacity = 1 }, Ct))
            .ShouldBeProblem(HttpStatusCode.NotFound, "scheduling.location_not_found");
        (await owner.PostAsJsonAsync($"/api/v1/gyms/{gym}/class-types", Spin(classes), Ct)).ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");

        // Through the other gym's routes: not a member, so the gym itself is 404.
        (await owner.GetAsync(new Uri($"/api/v1/gyms/{otherGym}/class-types", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "tenancy.gym_not_found");
    }

    [Fact]
    public async Task A_class_type_gets_a_public_picture_and_a_replaced_one_is_deleted()
    {
        var (gym, owner) = await OwnerAsync();
        var classes = await ServiceAsync(owner, gym, "Group classes", "Class");
        var id = (await PostJsonAsync(owner, $"/api/v1/gyms/{gym}/class-types", Spin(classes))).GetProperty("id").GetGuid();
        using var anonymous = new HttpClient();

        var first = await SetImageAsync(owner, gym, id, await UploadAsync(owner, gym, Png));
        (await anonymous.GetAsync(first, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var second = await SetImageAsync(owner, gym, id, await UploadAsync(owner, gym, Png));
        (await anonymous.GetAsync(first, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await owner.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/class-types", Ct)).EnumerateArray().Single().GetProperty("imageUrl").GetString().ShouldBe(second);

        (await owner.PutAsJsonAsync($"/api/v1/gyms/{gym}/class-types/{id}/image", new { fileName = await UploadAsync(owner, gym, "<svg/>"u8.ToArray()) }, Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "scheduling.image_invalid");
        var removed = await owner.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/class-types/{id}/image", UriKind.Relative), Ct);
        (await removed.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("imageUrl").ValueKind.ShouldBe(JsonValueKind.Null);
        (await anonymous.GetAsync(second, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private static object Spin(Guid service, int? minimum = 5, string color = "#3b82f6", int duration = 45) => new
    {
        name = "Spin", serviceId = service, color, defaultDurationMinutes = duration, defaultCapacity = 12, defaultMinParticipants = minimum,
        description = "45 minutes on the bike.",
    };

    private async Task<(Guid Gym, HttpClient Client)> OwnerAsync()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        return (gym, fixture.Api.ClientFor(owner.UserId));
    }

    private async Task<Guid> LocationAsync(Guid gym)
    {
        var id = Guid.CreateVersion7();
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO tenancy.locations (id, gym_id, name, time_zone, is_active, created_at, updated_at) VALUES ($1, $2, 'Centar', 'Europe/Skopje', true, now(), now())", id, gym);
        return id;
    }

    private async Task<Guid> ServiceAsync(HttpClient client, Guid gym, string name, string kind, bool requiresBooking = false) =>
        (await PostJsonAsync(client, $"/api/v1/gyms/{gym}/services", new { name, kind, requiresBooking })).GetProperty("id").GetGuid();

    private async Task<JsonElement> PostJsonAsync(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task ShouldRefuseAsync(Task<HttpResponseMessage> request, string fieldCode)
    {
        var response = await request;
        response.ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain(fieldCode);
    }

    private async Task<string> UploadAsync(HttpClient client, Guid gym, byte[] content)
    {
        var response = await client.PostAsync(new Uri($"/api/v1/gyms/{gym}/class-types/upload-url", UriKind.Relative), null, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var link = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        using var plain = new HttpClient();
        using var put = new HttpRequestMessage(HttpMethod.Put, link.GetProperty("uploadUrl").GetString()) { Content = new ByteArrayContent(content) };
        put.Headers.Add("x-ms-blob-type", "BlockBlob");
        (await plain.SendAsync(put, Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
        return link.GetProperty("fileName").GetString()!;
    }

    private async Task<string> SetImageAsync(HttpClient client, Guid gym, Guid id, string fileName)
    {
        var response = await client.PutAsJsonAsync($"/api/v1/gyms/{gym}/class-types/{id}/image", new { fileName }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("imageUrl").GetString()!;
    }
}
