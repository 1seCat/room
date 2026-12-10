using Komnata.Infrastructure.Configuration;
using Komnata.Infrastructure.Images;
using Komnata.Infrastructure.Persistence;
using Komnata.Infrastructure.Security;
using Komnata.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Komnata.Infrastructure;

/// <summary>Регистрация инфраструктурных сервисов.</summary>
public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Database")
            ?? throw new InvalidOperationException(
                "Не задана строка подключения к базе данных (ConnectionStrings:Database).");

        services.AddDbContext<AppDbContext>(options => options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .UseSnakeCaseNamingConvention());

        services.AddOptions<PasswordHashingOptions>().BindConfiguration(PasswordHashingOptions.SectionName);
        services.AddOptions<HibpOptions>().BindConfiguration(HibpOptions.SectionName);
        services.AddOptions<ImageProcessingOptions>().BindConfiguration(ImageProcessingOptions.SectionName);
        services.AddOptions<DatabaseOptions>().BindConfiguration(DatabaseOptions.SectionName);
        services.AddOptions<ObjectStorageOptions>().BindConfiguration(ObjectStorageOptions.SectionName);

        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddSingleton<IPasswordBreachChecker>(static provider =>
        {
            var checkers = new List<IPasswordChecker> { new CommonPasswordChecker() };
            if (provider.GetRequiredService<IOptions<HibpOptions>>().Value.Enabled)
            {
                checkers.Add(ActivatorUtilities.CreateInstance<HibpPasswordChecker>(provider));
            }

            return new CompositePasswordBreachChecker(checkers);
        });
        services.AddHttpClient(HibpPasswordChecker.HttpClientName, static (provider, client) =>
        {
            var options = provider.GetRequiredService<IOptions<HibpOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseUrl);
            client.Timeout = TimeSpan.FromSeconds(Math.Clamp(options.TimeoutSeconds, 1, 30));
        });

        services.AddSingleton<IImageProcessor, SkiaImageProcessor>();
        services.AddSingleton<IObjectStorage>(static provider =>
            new S3ObjectStorage(provider.GetRequiredService<IOptions<ObjectStorageOptions>>().Value));

        return services;
    }
}
