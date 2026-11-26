using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Infrastructure.Email;
using MSI.AI.BusinessAssistant.Infrastructure.Identity;
using MSI.AI.BusinessAssistant.Infrastructure.Jobs;
using MSI.AI.BusinessAssistant.Infrastructure.Meta;
using MSI.AI.BusinessAssistant.Infrastructure.Security;
using MSI.AI.BusinessAssistant.Infrastructure.Persistence;
using MSI.AI.BusinessAssistant.Infrastructure.Tenancy;

namespace MSI.AI.BusinessAssistant.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Health check tag for checks that must pass before the instance receives traffic.</summary>
    public const string ReadyTag = "ready";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<DatabaseOptions>()
            .Bind(configuration.GetSection(DatabaseOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<SmtpOptions>()
            .Bind(configuration.GetSection(SmtpOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<AppOptions>()
            .Bind(configuration.GetSection(AppOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddScoped<ITenantContext, TenantContext>();
        services.AddScoped<TenantWriteGuardInterceptor>();

        services.AddDbContext<AppDbContext>((sp, options) =>
        {
            var db = sp.GetRequiredService<IOptions<DatabaseOptions>>().Value;
            options
                .UseNpgsql(db.ConnectionString, npgsql =>
                    npgsql.MigrationsHistoryTable("__ef_migrations_history"))
                .UseSnakeCaseNamingConvention()
                .AddInterceptors(sp.GetRequiredService<TenantWriteGuardInterceptor>());
        });
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<ISerialAllocator, SerialAllocator>();

        // Channels, Meta Graph API, token encryption, background jobs
        services.AddOptions<MetaOptions>().Bind(configuration.GetSection(MetaOptions.SectionName));
        services.AddOptions<TokenEncryptionOptions>().Bind(configuration.GetSection(TokenEncryptionOptions.SectionName));
        services.AddOptions<WorkerOptions>().Bind(configuration.GetSection(WorkerOptions.SectionName));
        services.AddSingleton<ITokenProtector, TokenProtector>();
        services.AddHttpClient<IMessengerClient, MetaGraphClient>(http => http.Timeout = TimeSpan.FromSeconds(15));
        services.AddSingleton<JobRunner>();
        services.AddHostedService<JobWorker>();

        // AI provider (Phase 5). The key is optional: without it the AI stays off and everything else works.
        services.AddOptions<MSI.AI.BusinessAssistant.Infrastructure.Ai.AiOptions>()
            .Bind(configuration.GetSection(MSI.AI.BusinessAssistant.Infrastructure.Ai.AiOptions.SectionName));
        services.AddSingleton<IAiConfiguration, MSI.AI.BusinessAssistant.Infrastructure.Ai.AiConfiguration>();
        services.AddSingleton<IAiChatClientFactory, MSI.AI.BusinessAssistant.Infrastructure.Ai.AnthropicChatClientFactory>();
        services.AddScoped<IAiUsageCounter, MSI.AI.BusinessAssistant.Infrastructure.Ai.AiUsageCounter>();

        services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                // NIST-style: length over composition rules. Matches the request validators.
                options.Password.RequiredLength = 10;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredUniqueChars = 1;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                // Email confirmation is enforced in LoginHandler AFTER the password check,
                // so the sign-in response never reveals whether an email is registered.
                options.SignIn.RequireConfirmedEmail = false;
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddUserStore<ProtectedUserStore>()   // encrypts authenticator keys and recovery codes
            .AddSignInManager()
            .AddDefaultTokenProviders();

        services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(3));
        // Re-validate the security stamp often so password resets sign out other sessions quickly.
        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(5));

        // Keys for cookies and Identity tokens must survive container restarts (VPS deployment).
        services.AddDataProtection()
            .SetApplicationName("msi-ai-business-assistant")
            .PersistKeysToDbContext<AppDbContext>();

        services.AddScoped<IIdentityService, IdentityService>();
        services.AddScoped<IEmailSender, SmtpEmailSender>();
        services.AddSingleton<IAppLinks, AppLinks>();

        services.AddHealthChecks()
            .AddDbContextCheck<AppDbContext>("database", tags: [ReadyTag]);

        return services;
    }
}
