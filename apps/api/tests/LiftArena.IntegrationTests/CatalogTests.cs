using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LiftArena.SharedKernel.Auditing;

namespace LiftArena.IntegrationTests;

/// <summary>#30 services and #31 offers: rules per kind and type, ETags, archiving, the starter template, permissions.</summary>
public class CatalogTests(DatabaseFixture fixture)
{
    private string Admin => fixture.AdminConnectionString;

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Settings_that_dont_belong_to_the_kind_are_ignored_and_the_kind_never_changes()
    {
        var (gym, client) = await OwnerAsync();

        var appointment = await PostJsonAsync(client, $"/api/v1/gyms/{gym}/services", new { name = "Massage", kind = "Appointment", requiresApproval = false, durationMinutes = 45 });
        appointment.GetProperty("durationMinutes").GetInt32().ShouldBe(45);
        var pt = await PostJsonAsync(client, $"/api/v1/gyms/{gym}/services", new { name = "PT", kind = "Appointment", requiresApproval = true });
        pt.GetProperty("durationMinutes").GetInt32().ShouldBe(60, "default length");
        var classes = await PostJsonAsync(client, $"/api/v1/gyms/{gym}/services", new { name = "Spinning", kind = "Class", requiresApproval = true, requiresBooking = true });
        classes.GetProperty("requiresApproval").GetBoolean().ShouldBeFalse("only appointments are approved");
        classes.GetProperty("requiresBooking").GetBoolean().ShouldBeFalse("only facilities choose slots or walk-in");
        classes.GetProperty("durationMinutes").ValueKind.ShouldBe(JsonValueKind.Null);

        var renamed = await client.PutAsJsonAsync($"/api/v1/gyms/{gym}/services/{classes.GetProperty("id").GetGuid()}", new { name = "Group spinning", kind = "Access" }, Ct);
        (await renamed.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("kind").GetString().ShouldBe("Class");
    }

    [Fact]
    public async Task An_offer_packages_services_with_limits_and_is_edited_with_the_current_etag()
    {
        var (gym, client) = await OwnerAsync();
        var access = await ServiceAsync(client, gym, "Gym access", "Access");
        var sauna = await ServiceAsync(client, gym, "Sauna", "Facility");

        var created = await client.PostAsJsonAsync($"/api/v1/gyms/{gym}/plans", Premium(access, sauna), Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var plan = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = plan.GetProperty("id").GetGuid();
        plan.GetProperty("price").GetProperty("amount").GetInt64().ShouldBe(250000);
        plan.GetProperty("entitlements").EnumerateArray().Select(e => $"{e.GetProperty("serviceName").GetString()} {e.GetProperty("allowanceType").GetString()} {e.GetProperty("quantity")}")
            .ShouldBe(["Gym access Unlimited ", "Sauna PerPeriod 4"]);

        var read = await client.GetAsync(new Uri($"/api/v1/gyms/{gym}/plans/{id}", UriKind.Relative), Ct);
        var etag = read.Headers.ETag!.Tag;

        // Sauna dropped, price raised. A second editor still holding the old version is refused.
        var changed = new { name = "Premium", price = Mkd(2_800), billingType = "Recurring", interval = "Month", locationAccess = "AllLocations",
            minimumCommitmentMonths = 0, maxFreezeDaysPerYear = 0, entitlements = new[] { new { serviceId = access, allowanceType = "Unlimited" } } };
        var saved = await PutAsync(client, $"/api/v1/gyms/{gym}/plans/{id}", changed, etag);
        saved.StatusCode.ShouldBe(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
        (await saved.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("entitlements").GetArrayLength().ShouldBe(1);
        (await PutAsync(client, $"/api/v1/gyms/{gym}/plans/{id}", changed, etag)).ShouldBeProblem(HttpStatusCode.PreconditionFailed, "common.precondition_failed");
        (await PutAsync(client, $"/api/v1/gyms/{gym}/plans/{id}", changed, null)).ShouldBeProblem(HttpStatusCode.PreconditionRequired, "common.precondition_required");

        // Audited (#182): created, then the price change with the old and new terms; the refused edits left no entry.
        (await AuditTrail.SingleAsync(Admin, gym, AuditActions.OfferCreated)).After!.Value.GetProperty("name").GetString().ShouldBe("Premium");
        var change = await AuditTrail.SingleAsync(Admin, gym, AuditActions.OfferChanged);
        change.Before!.Value.GetProperty("price").GetProperty("amount").GetInt64().ShouldBe(250000);
        change.After!.Value.GetProperty("price").GetProperty("amount").GetInt64().ShouldBe(280000);
    }

    [Theory]
    [InlineData("Recurring", null, null, "billing.interval_required")]
    [InlineData("OneTime", null, null, "billing.validity_invalid")]
    [InlineData("OneTime", null, 1000, "billing.validity_invalid")]
    public async Task Recurring_offers_need_an_interval_and_one_time_offers_a_validity(string type, string? interval, int? validityDays, string code)
    {
        var (gym, client) = await OwnerAsync();
        var access = await ServiceAsync(client, gym, "Gym access", "Access");

        var response = await client.PostAsJsonAsync($"/api/v1/gyms/{gym}/plans", new
        {
            name = "X", price = Mkd(100), billingType = type, interval, validityDays, locationAccess = "AllLocations",
            minimumCommitmentMonths = 0, maxFreezeDaysPerYear = 0, entitlements = new[] { new { serviceId = access, allowanceType = "Unlimited" } },
        }, Ct);

        response.ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed");
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain(code);
    }

    [Fact]
    public async Task Offers_refuse_bad_limits_other_currencies_foreign_services_and_foreign_locations()
    {
        var (gym, client) = await OwnerAsync();
        var (otherGym, otherClient) = await OwnerAsync();
        var access = await ServiceAsync(client, gym, "Gym access", "Access");
        var foreignService = await ServiceAsync(otherClient, otherGym, "Not yours", "Access");
        var foreignLocation = await LocationAsync(otherGym);

        async Task<string> Errors(object body) => await (await client.PostAsJsonAsync($"/api/v1/gyms/{gym}/plans", body, Ct)).Content.ReadAsStringAsync(Ct);
        object Offer(object price, object entitlement, string access = "AllLocations", Guid[]? locations = null) => new
        {
            name = "X", price, billingType = "Recurring", interval = "Month", locationAccess = access, locationIds = locations,
            minimumCommitmentMonths = 0, maxFreezeDaysPerYear = 0, entitlements = new[] { entitlement },
        };

        (await Errors(Offer(Mkd(100), new { serviceId = access, allowanceType = "PerPeriod", quantity = 4 }))).ShouldContain("billing.entitlement_invalid"); // no period
        (await Errors(Offer(new { amount = 100, currency = "EUR" }, new { serviceId = access, allowanceType = "Unlimited" }))).ShouldContain("billing.currency_invalid");
        (await Errors(Offer(Mkd(100), new { serviceId = foreignService, allowanceType = "Unlimited" }))).ShouldContain("billing.service_invalid");
        (await Errors(Offer(Mkd(100), new { serviceId = access, allowanceType = "Unlimited" }, "SelectedLocations", []))).ShouldContain("billing.locations_required");
        (await Errors(Offer(Mkd(100), new { serviceId = access, allowanceType = "Unlimited" }, "SelectedLocations", [foreignLocation]))).ShouldContain("billing.location_invalid");
    }

    [Fact]
    public async Task A_service_in_an_active_offer_cant_be_archived_until_the_offer_is()
    {
        var (gym, client) = await OwnerAsync();
        var access = await ServiceAsync(client, gym, "Gym access", "Access");
        var plan = await PostJsonAsync(client, $"/api/v1/gyms/{gym}/plans", Premium(access, null));
        var planId = plan.GetProperty("id").GetGuid();

        (await client.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/services/{access}", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.Conflict, "billing.service_in_use");

        (await client.PostAsync(new Uri($"/api/v1/gyms/{gym}/plans/{planId}/archive", UriKind.Relative), null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.DeleteAsync(new Uri($"/api/v1/gyms/{gym}/services/{access}", UriKind.Relative), Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/plans", Ct)).GetArrayLength().ShouldBe(0, "archived offers are hidden by default");
        (await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/plans?includeArchived=true", Ct)).GetArrayLength().ShouldBe(1);
        (await client.PostAsync(new Uri($"/api/v1/gyms/{gym}/plans/{planId}/restore", UriKind.Relative), null, Ct))
            .ShouldBeProblem(HttpStatusCode.BadRequest, "common.validation_failed"); // its service is archived
    }

    [Fact]
    public async Task The_starter_template_fills_an_empty_catalog_once_in_the_gyms_language()
    {
        var (gym, client) = await OwnerAsync();

        var applied = await client.PostAsync(new Uri($"/api/v1/gyms/{gym}/catalog/starter-template", UriKind.Relative), null, Ct);
        applied.StatusCode.ShouldBe(HttpStatusCode.OK, await applied.Content.ReadAsStringAsync(Ct));
        var template = await applied.Content.ReadFromJsonAsync<JsonElement>(Ct);
        template.GetProperty("services").EnumerateArray().Select(s => s.GetProperty("name").GetString())
            .ShouldBe(["Влез во теретана", "Полуперсонален тренинг", "Персонален тренинг"], ignoreOrder: true);
        var plans = template.GetProperty("plans").EnumerateArray().ToDictionary(p => p.GetProperty("name").GetString()!);
        plans["Месечна"].GetProperty("price").GetProperty("amount").GetInt64().ShouldBe(180000);
        plans["Персонален тренинг – 12 термини"].GetProperty("validityDays").GetInt32().ShouldBe(30);
        plans["Месечна со тренер"].GetProperty("entitlements").GetArrayLength().ShouldBe(2);

        (await client.PostAsync(new Uri($"/api/v1/gyms/{gym}/catalog/starter-template", UriKind.Relative), null, Ct))
            .ShouldBeProblem(HttpStatusCode.Conflict, "billing.catalog_not_empty");

        var steps = (await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/onboarding", Ct)).GetProperty("steps").EnumerateArray();
        steps.Single(s => s.GetProperty("key").GetString() == "catalog").GetProperty("status").GetString().ShouldBe("Done");
    }

    [Theory]
    [InlineData("Manager", HttpStatusCode.OK, HttpStatusCode.Created)]
    [InlineData("FrontDesk", HttpStatusCode.OK, HttpStatusCode.Forbidden)]
    [InlineData("Trainer", HttpStatusCode.OK, HttpStatusCode.Forbidden)]
    [InlineData("Member", HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    public async Task Staff_see_the_catalog_and_owners_and_managers_change_it(string role, HttpStatusCode read, HttpStatusCode write)
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var person = await TestData.AddPersonAsync(Admin, gym, roles: [role]);
        var client = fixture.Api.ClientFor(person.UserId);

        (await client.GetAsync(new Uri($"/api/v1/gyms/{gym}/plans", UriKind.Relative), Ct)).StatusCode.ShouldBe(read);
        (await client.PostAsJsonAsync($"/api/v1/gyms/{gym}/services", new { name = "Sauna", kind = "Facility" }, Ct)).StatusCode.ShouldBe(write);
    }

    [Fact]
    public async Task Another_gyms_offers_are_invisible()
    {
        var (gym, client) = await OwnerAsync();
        var (otherGym, otherClient) = await OwnerAsync();
        var access = await ServiceAsync(otherClient, otherGym, "Gym access", "Access");
        var foreign = (await PostJsonAsync(otherClient, $"/api/v1/gyms/{otherGym}/plans", Premium(access, null))).GetProperty("id").GetGuid();

        (await client.GetAsync(new Uri($"/api/v1/gyms/{gym}/plans/{foreign}", UriKind.Relative), Ct)).ShouldBeProblem(HttpStatusCode.NotFound, "billing.plan_not_found");
        (await client.GetFromJsonAsync<JsonElement>($"/api/v1/gyms/{gym}/plans", Ct)).GetArrayLength().ShouldBe(0);
    }

    private static object Mkd(long denars) => new { amount = denars * 100, currency = "MKD" };

    private static object Premium(Guid access, Guid? sauna) => new
    {
        name = "Premium", price = Mkd(2_500), billingType = "Recurring", interval = "Month", locationAccess = "AllLocations",
        minimumCommitmentMonths = 3, maxFreezeDaysPerYear = 30,
        entitlements = sauna is { } s
            ? new object[] { new { serviceId = access, allowanceType = "Unlimited" }, new { serviceId = s, allowanceType = "PerPeriod", quantity = 4, period = "Month" } }
            : [new { serviceId = access, allowanceType = "Unlimited" }],
    };

    private async Task<(Guid Gym, HttpClient Client)> OwnerAsync()
    {
        var gym = await TestData.CreateGymAsync(Admin);
        var owner = await TestData.AddPersonAsync(Admin, gym, roles: ["Owner"]);
        return (gym, fixture.Api.ClientFor(owner.UserId));
    }

    private async Task<Guid> ServiceAsync(HttpClient client, Guid gym, string name, string kind) =>
        (await PostJsonAsync(client, $"/api/v1/gyms/{gym}/services", new { name, kind })).GetProperty("id").GetGuid();

    private async Task<Guid> LocationAsync(Guid gym)
    {
        var id = Guid.CreateVersion7();
        await TestData.ExecuteAsync(Admin,
            "INSERT INTO tenancy.locations (id, gym_id, name, time_zone, is_active, created_at, updated_at) VALUES ($1, $2, 'Elsewhere', 'Europe/Skopje', true, now(), now())", id, gym);
        return id;
    }

    private async Task<JsonElement> PostJsonAsync(HttpClient client, string url, object body)
    {
        var response = await client.PostAsJsonAsync(url, body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private Task<HttpResponseMessage> PutAsync(HttpClient client, string url, object body, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, url) { Content = JsonContent.Create(body) };
        if (ifMatch is not null)
        {
            request.Headers.IfMatch.Add(new EntityTagHeaderValue(ifMatch));
        }

        return client.SendAsync(request, Ct);
    }
}
