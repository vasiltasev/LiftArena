using FluentValidation;
using LiftArena.Identity.Contracts;
using LiftArena.Identity.Domain;
using LiftArena.Identity.Email;
using LiftArena.Identity.Features;
using LiftArena.Identity.Persistence;
using LiftArena.Identity.Tokens;
using LiftArena.SharedKernel.Hosting;
using LiftArena.SharedKernel.Messaging;
using LiftArena.SharedKernel.Persistence;
using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace LiftArena.Identity;

/// <summary>Accounts, login, tokens and sessions (ADR 0007). The host's default authentication scheme is set here (JWT bearer).</summary>
public static class IdentityModule
{
    public static IServiceCollection AddIdentityModule(this IServiceCollection services)
    {
        services.AddModuleDbContext<IdentityModuleDbContext>(IdentityModuleDbContext.SchemaName);
        services.AddScoped<IDevelopmentSeeder, IdentityDevelopmentSeeder>();
        services.AddScoped<IIdentityApi, IdentityApi>();
        services.AddValidatorsFromAssembly(typeof(IdentityModule).Assembly, includeInternalTypes: true);

        services.AddOptions<DemoOptions>().BindConfiguration(DemoOptions.Section);
        var auth = services.AddOptions<AuthOptions>().BindConfiguration(AuthOptions.Section).ValidateDataAnnotations();
        if (!BuildTime.IsGeneratingOpenApiDocument)
        {
            auth.ValidateOnStart(); // a missing or short signing key stops the app at boot, not at the first login
        }

        // ASP.NET Core Identity without its EF tables: UserManager on our own store and User entity.
        services.AddIdentityCore<User>(o =>
            {
                o.User.RequireUniqueEmail = true;
                o.Password.RequiredLength = 10;
                o.Password.RequireDigit = false;
                o.Password.RequireLowercase = false;
                o.Password.RequireUppercase = false;
                o.Password.RequireNonAlphanumeric = false;
                o.Tokens.PasswordResetTokenProvider = PasswordResetTokenProvider.ProviderName;
            })
            .AddUserStore<UserStore>()
            .AddDefaultTokenProviders()
            .AddTokenProvider<PasswordResetTokenProvider>(PasswordResetTokenProvider.ProviderName);
        services.AddOptions<DataProtectionTokenProviderOptions>()
            .Configure<IOptions<AuthOptions>>((o, a) => o.TokenLifespan = a.Value.ConfirmationLinkLifetime);
        services.AddOptions<PasswordResetTokenProviderOptions>()
            .Configure<IOptions<AuthOptions>>((o, a) =>
            {
                o.Name = PasswordResetTokenProvider.ProviderName;
                o.TokenLifespan = a.Value.PasswordResetLinkLifetime;
            });

        // One key ring for every instance and mode (the worker creates tokens, the API checks them), in the database.
        services.AddDataProtection().SetApplicationName("LiftArena");
        services.AddSingleton<IConfigureOptions<KeyManagementOptions>>(sp => new ConfigureOptions<KeyManagementOptions>(
            o => o.XmlRepository = new DatabaseXmlRepository(sp.GetRequiredService<IServiceScopeFactory>())));

        services.AddScoped<AccessTokens>();
        services.AddScoped<RefreshTokens>();
        services.AddScoped<SessionCheck>();
        services.AddMemoryCache();
        services.AddSingleton<LoginThrottle>();
        services.AddScoped<RegisterHandler>();
        services.AddScoped<LoginHandler>();

        services.AddDomainEventHandler<ConfirmationRequested, SendConfirmationEmail>();
        services.AddDomainEventHandler<PasswordResetRequested, SendPasswordResetEmail>();
        services.AddDomainEventHandler<RegistrationAttempted, SendAccountExistsEmail>();

        // JWT bearer is the default scheme: "Authorization: Bearer <access token>". MapInboundClaims = false keeps the
        // claim names as issued ("sub", "sid") instead of Microsoft's long legacy URIs.
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<AuthOptions>>((jwt, a) =>
            {
                jwt.MapInboundClaims = false;
                jwt.TokenValidationParameters = AccessTokens.ValidationParameters(a.Value);
                jwt.Events = new JwtBearerEvents
                {
                    OnTokenValidated = context => context.HttpContext.RequestServices.GetRequiredService<SessionCheck>().ValidateAsync(context),

                    // WebSockets can't send headers from browsers: the live hub (#169) takes the token from the query string,
                    // and only there (it never appears in other URLs or their logs).
                    OnMessageReceived = context =>
                    {
                        if (context.Request.Path.StartsWithSegments("/hubs") && context.Request.Query["access_token"].ToString() is { Length: > 0 } token)
                        {
                            context.Token = token;
                        }

                        return Task.CompletedTask;
                    },
                };
            });

        return services;
    }

    public static ApiGroups MapIdentityEndpoints(this ApiGroups groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        RegisterEndpoint.Map(groups.Auth);
        LoginEndpoint.Map(groups.Auth);
        DemoLoginEndpoints.Map(groups.Auth);
        SessionEndpoints.Map(groups.Auth);
        EmailLinkEndpoints.Map(groups.Auth);
        MySessionsEndpoints.Map(groups.Me);
        MeEndpoints.Map(groups.Me);
        PhotoEndpoints.Map(groups.Me);
        return groups;
    }
}
