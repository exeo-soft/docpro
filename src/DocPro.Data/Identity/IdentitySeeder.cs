using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DocPro.Data.Identity;

/// <summary>
/// Idempotent startup seeding: the two <see cref="DocProRoles"/>, and the first administrator
/// from configuration. Safe to run on every startup (PLAN.md §10 Phase 1).
/// </summary>
public static partial class IdentitySeeder
{
    public static async Task SeedAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(IdentitySeeder));

        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in DocProRoles.All)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                await roleManager.CreateAsync(new IdentityRole(role));
            }
        }

        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var existingAdmins = await userManager.GetUsersInRoleAsync(DocProRoles.Administrator);
        if (existingAdmins.Count > 0)
        {
            return;
        }

        var configuration = services.GetRequiredService<IConfiguration>();
        var email = configuration["Seed:AdminEmail"];
        var password = configuration["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            Log.NoAdminConfigured(logger);
            return;
        }

        var admin = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            DisplayName = "Administrator",
        };

        var result = await userManager.CreateAsync(admin, password);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Failed to seed the first administrator: {string.Join(", ", result.Errors.Select(e => e.Description))}");
        }

        await userManager.AddToRoleAsync(admin, DocProRoles.Administrator);
        Log.AdminSeeded(logger, email);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "No administrator exists and 'Seed:AdminEmail'/'Seed:AdminPassword' are not configured — skipping.")]
        public static partial void NoAdminConfigured(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "Seeded first administrator '{Email}'.")]
        public static partial void AdminSeeded(ILogger logger, string email);
    }
}
