using LiftArena.Analytics.Contracts;
using LiftArena.Identity.Contracts;
using Npgsql;

namespace LiftArena.Host.Demo;

/// <summary>
/// "--mode demo" (#206): replaces the two demo gyms, Iron Peak and Zen Flow, with fresh sample data covering the last
/// three months, then rebuilds their analytics. Safe to run again at any time (the nightly reset, #207): the demo gyms'
/// rows and the demo people's own rows are deleted first, accounts are kept.
/// <para>
/// Accounts are created through Identity's contract (real password hashing); everything else is written as fixture rows
/// by <see cref="DemoWriter"/> in one transaction, so a failed run leaves the previous demo untouched.
/// </para>
/// </summary>
public sealed partial class DemoSeeder(
    NpgsqlDataSource dataSource, IServiceScopeFactory scopes, TimeProvider clock, ILogger<DemoSeeder> logger)
{
    /// <summary>Every demo account's password (shown on the demo page; the demo login, #207, needs none).</summary>
    public const string Password = "LiftArena-demo-1";

    public static readonly Guid IronPeakId = Guid.Parse("01940000-0000-7000-8000-00000000a001");
    public static readonly Guid ZenFlowId = Guid.Parse("01940000-0000-7000-8000-00000000a002");

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Skopje");
        var gyms = new[] { IronPeak(), ZenFlow() };
        var users = await AccountsAsync(gyms.SelectMany(g => g.People).DistinctBy(p => p.Email).ToList(), cancellationToken);

        // A Stripe test account already onboarded on the platform (Demo:StripeAccounts:IronPeak = "acct_…"), so the demo
        // can take card payments with Stripe's test cards; written back after every reset. Not a secret: it's useless
        // without the platform's secret key. Unset = the demo gym takes cash only.
        IConfigurationSection accounts;
        await using (var scope = scopes.CreateAsyncScope())
        {
            accounts = scope.ServiceProvider.GetRequiredService<IConfiguration>().GetSection("Demo:StripeAccounts");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var writer = new DemoWriter(connection, now);
        await writer.LoadColumnsAsync(cancellationToken);

        // The demo gyms by their fixed IDs, and gyms that took the demo slugs before (the development seeder's).
        var old = new List<Guid>();
        await using (var find = new NpgsqlCommand("SELECT id FROM tenancy.gyms WHERE id = ANY($1) OR slug = ANY($2)", connection, transaction))
        {
            find.Parameters.Add(new NpgsqlParameter { Value = gyms.Select(g => g.Id).ToArray() });
            find.Parameters.Add(new NpgsqlParameter { Value = gyms.Select(g => g.Slug).ToArray() });
            await using var reader = await find.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                old.Add(reader.GetGuid(0));
            }
        }

        await writer.DeleteGymsAsync([.. old], transaction, cancellationToken);
        await writer.DeletePeopleRowsAsync([.. users.Values], transaction, cancellationToken);

        foreach (var gym in gyms)
        {
            new DemoGymBuilder(writer, gym, users, now, zone, accounts[gym.Name.Replace(" ", "", StringComparison.Ordinal)]).Build();
        }

        var rows = writer.Count;
        await writer.FlushAsync(transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogWritten(rows);

        await using (var scope = scopes.CreateAsyncScope())
        {
            var analytics = scope.ServiceProvider.GetRequiredService<IAnalyticsApi>();
            foreach (var gym in gyms)
            {
                await analytics.RebuildAsync(gym.Id, DemoGymBuilder.HistoryDays + 1, cancellationToken);
            }
        }

        LogDone();
        return 0;
    }

    private async Task<Dictionary<string, Guid>> AccountsAsync(List<DemoPerson> people, CancellationToken cancellationToken)
    {
        var users = new Dictionary<string, Guid>(StringComparer.Ordinal);
        await using var scope = scopes.CreateAsyncScope();
        var identity = scope.ServiceProvider.GetRequiredService<IIdentityApi>();
        var phone = 70_100_000;
        foreach (var person in people)
        {
            phone += 137;
            var id = await identity.FindUserIdByEmailAsync(person.Email, cancellationToken)
                ?? await identity.CreateConfirmedAccountAsync(
                    new NewAccount(person.Email, Password, person.FirstName, person.LastName, $"+389{phone}", person.BirthDate, person.Gender, person.Language,
                        person.Role == "Member" ? "Close family" : null, person.Role == "Member" ? $"+389{phone + 1}" : null),
                    cancellationToken)
                ?? throw new InvalidOperationException($"Demo account {person.Email} could not be created.");
            users[person.Email] = id;
        }

        return users;
    }

    private static DateOnly Born(int year, int month, int day) => new(year, month, day);

    private static DemoGymSpec IronPeak()
    {
        const string domain = "ironpeak.local";
        DemoPerson Member(string first, string last, string gender, string plan, int since, int year) =>
            new($"{first.ToLowerInvariant()}.{last.ToLowerInvariant()}@{domain}", first, last, gender, Born(year, 1 + since % 12, 1 + since % 27), "mk", "Member", plan == "-" ? null : plan, since);

        return new DemoGymSpec(
            IronPeakId, "iron-peak", "Iron Peak", "Сила и кондиција во центарот на Скопје", "mk", "pro", ("#B91C1C", "#1F2937", "#F59E0B", "Montserrat"),
            [("Центар", "ул. Македонија 12", 80), ("Аеродром", "бул. Јане Сандански 88", 50)],
            [
                new("monthly", "Месечна", 1800, true, null, ["Access"], "Неограничен пристап во теретаната."),
                new("trainer", "Месечна со тренер", 3000, true, null, ["Access", "SemiPersonal"], "Теретана и тренер на подот во неговото работно време."),
                new("premium", "Премиум", 3500, true, null, ["Access", "Class:12", "Sauna:4"], "Теретана, 12 групни часа и 4 сауни месечно."),
                new("pt12", "Персонален тренинг – 12 термини", 9000, false, 60, ["Access", "PT:12t"], "12 тренинзи еден на еден во 60 дена."),
                new("massage", "Масажа – 5 третмани", 6000, false, 90, ["Massage:5t"], "5 масажи во 90 дена."),
                new("day", "Дневна карта", 300, false, 1, ["Access"], "Еден ден во теретаната."),
            ],
            [
                new("Spin", "#3B82F6", 45, 12, 1 | 4, new TimeOnly(18, 0), $"marko.trajkovski@{domain}", "Студио"),
                new("CrossFit", "#F97316", 60, 14, 2 | 8, new TimeOnly(19, 0), $"ivana.stojanova@{domain}", "Студио", 4),
                new("HIIT", "#10B981", 45, 12, 32, new TimeOnly(10, 0), $"marko.trajkovski@{domain}", "Студио"),
                new("Мобилност", "#8B5CF6", 50, 10, 16, new TimeOnly(7, 30), $"ivana.stojanova@{domain}", "Студио"),
            ],
            [
                new($"owner@{domain}", "Ana", "Petrovska", "Female", Born(1988, 4, 12), "mk", "Owner"),
                new($"stefan.nikolovski@{domain}", "Stefan", "Nikolovski", "Male", Born(1990, 9, 3), "mk", "Manager"),
                new($"marija.ilievska@{domain}", "Marija", "Ilievska", "Female", Born(1997, 2, 21), "mk", "FrontDesk"),
                new($"marko.trajkovski@{domain}", "Marko", "Trajkovski", "Male", Born(1992, 7, 8), "mk", "Trainer"),
                new($"ivana.stojanova@{domain}", "Ivana", "Stojanova", "Female", Born(1994, 11, 30), "mk", "Trainer"),
                new($"bojana.kostova@{domain}", "Bojana", "Kostova", "Female", Born(1991, 5, 16), "mk", "Specialist"),
                Member("Elena", "Stojanovska", "Female", "premium", 240, 1993), Member("Bojan", "Angelov", "Male", "trainer", 180, 1989),
                Member("Sara", "Nikolova", "Female", "premium", 150, 1998), Member("Filip", "Jovanovski", "Male", "monthly", 300, 1995),
                Member("Ivan", "Dimitrov", "Male", "pt12", 25, 1987), Member("Kristina", "Popovska", "Female", "premium", 75, 2000),
                Member("Nikola", "Ristovski", "Male", "trainer", 95, 1991), Member("Teodora", "Mitreska", "Female", "premium", 60, 1999),
                Member("Aleksandar", "Spasovski", "Male", "monthly|cancelled", 145, 1994), Member("Martina", "Velkovska", "Female", "premium", 210, 1996),
                Member("Goran", "Trpkovski", "Male", "monthly|frozen", 170, 1985), Member("Simona", "Kirovska", "Female", "premium", 30, 2001),
                Member("Darko", "Pavlovski", "Male", "trainer", 55, 1990), Member("Jovana", "Atanasova", "Female", "massage", 20, 1992),
                Member("Viktor", "Mladenovski", "Male", "monthly|overdue", 130, 1993), Member("Natasha", "Georgievska", "Female", "premium|ending", 110, 1997),
                Member("Petar", "Bogdanovski", "Male", "monthly|expired", 140, 1988), Member("Ema", "Lazarevska", "Female", "premium", 85, 2002),
                Member("Hristijan", "Todorov", "Male", "trainer", 15, 1998), Member("Ana", "Markovska", "Female", "monthly", 12, 1995),
                Member("Dejan", "Kostadinov", "Male", "pt12", 40, 1986), Member("Monika", "Zafirovska", "Female", "premium", 190, 1994),
                Member("Blagoj", "Ivanov", "Male", "monthly|overdue", 220, 1984), Member("Ivona", "Petrushevska", "Female", "premium|frozen", 160, 1999),
                Member("Zoran", "Dimovski", "Male", "monthly|expired", 100, 1983), Member("Katerina", "Spirovska", "Female", "monthly", 6, 2003),
                Member("Mihail", "Andonov", "Male", "-", 3, 2000), Member("Elena", "Dimeska", "Female", "-", 1, 1997),
                Member("Luka", "Petkovski", "Male", "trainer", 70, 1996), Member("Marija", "Gjorgjievska", "Female", "premium", 125, 1993),
            ],
            Sauna: true);
    }

    private static DemoGymSpec ZenFlow()
    {
        const string domain = "zenflow.local";
        DemoPerson Member(string first, string last, string gender, string plan, int since, int year, string language = "en") =>
            new($"{first.ToLowerInvariant()}.{last.ToLowerInvariant()}@{domain}", first, last, gender, Born(year, 1 + since % 12, 1 + since % 27), language, "Member", plan == "-" ? null : plan, since);

        return new DemoGymSpec(
            ZenFlowId, "zen-flow", "Zen Flow", "Yoga, pilates and strength in Karposh", "en", "starter", ("#0F766E", "#334155", "#F472B6", "Manrope"),
            [("Karposh", "Partizanska 45", 30)],
            [
                new("unlimited", "Unlimited classes", 2400, true, null, ["Access", "Class"], "Every class, every week."),
                new("eight", "8 classes a month", 1800, true, null, ["Access", "Class:8"], "Eight classes each month."),
                new("drop", "Drop-in class", 400, false, 1, ["Class:1t"], "One class, any day."),
            ],
            [
                new("Yoga", "#0EA5E9", 60, 16, 1 | 4 | 16, new TimeOnly(18, 0), $"lea.hoxha@{domain}", "Studio"),
                new("Pilates", "#EC4899", 50, 12, 2 | 8, new TimeOnly(9, 30), $"tamara.ristova@{domain}", "Studio", 3),
                new("Pilates Flow", "#DB2777", 50, 12, 2 | 8, new TimeOnly(19, 0), $"tamara.ristova@{domain}", "Studio", 3),
                new("Weekend Flow", "#84CC16", 75, 16, 32, new TimeOnly(10, 0), $"lea.hoxha@{domain}", "Studio"),
            ],
            [
                new($"owner@{domain}", "Elena", "Stojanovska", "Female", Born(1986, 3, 2), "en", "Owner"),
                new($"desk@{domain}", "Mila", "Andreeva", "Female", Born(1999, 6, 14), "en", "FrontDesk"),
                new($"lea.hoxha@{domain}", "Lea", "Hoxha", "Female", Born(1991, 10, 10), "en", "Trainer"),
                new($"tamara.ristova@{domain}", "Tamara", "Ristova", "Female", Born(1993, 1, 25), "en", "Trainer"),
                new("owner@ironpeak.local", "Ana", "Petrovska", "Female", Born(1988, 4, 12), "mk", "Member", "eight", 120),
                Member("Sophie", "Turner", "Female", "unlimited", 200, 1995), Member("Daniel", "Weber", "Male", "eight", 90, 1990),
                Member("Ana", "Ilic", "Female", "unlimited", 60, 1998), Member("Marta", "Kowalska", "Female", "eight", 150, 1992, "en"),
                Member("Jana", "Trajkova", "Female", "unlimited", 30, 2000, "mk"), Member("Luka", "Novak", "Male", "eight", 75, 1994),
                Member("Irena", "Popova", "Female", "unlimited", 110, 1989, "mk"), Member("Clara", "Martin", "Female", "eight", 20, 1997),
                Member("Vesna", "Kovac", "Female", "unlimited|frozen", 140, 1987), Member("Emma", "Rossi", "Female", "eight", 10, 2001),
                Member("Biljana", "Stefanova", "Female", "unlimited", 230, 1985, "mk"), Member("Nina", "Horvat", "Female", "eight|expired", 100, 1996),
                Member("Mateja", "Zupan", "Female", "unlimited|cancelled", 95, 1999), Member("Tom", "Becker", "Male", "drop", 2, 1993),
                Member("Sara", "Lindqvist", "Female", "eight", 160, 1991), Member("Maja", "Jovanova", "Female", "unlimited", 80, 1995, "mk"),
                Member("Olivia", "Brown", "Female", "-", 1, 2002),
            ],
            Sauna: false);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo data: {Rows} rows written")]
    private partial void LogWritten(int rows);

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo data ready, analytics rebuilt")]
    private partial void LogDone();
}
