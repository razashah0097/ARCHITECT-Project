using ArchitectPortal.Domain.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ArchitectPortal.Domain;

public static class DependencyInjection
{
    public static IServiceCollection AddPortalDomain(this IServiceCollection services)
    {
        return services
            .AddSingleton(TimeProvider.System)
            .AddSingleton<PortalClock>()
            .AddScoped<FeeService>()
            .AddScoped<NotificationService>()
            .AddScoped<FileService>()
            .AddScoped<RequestService>()
            .AddScoped<ChallanService>()
            .AddScoped<PortalAccessService>()
            .AddScoped<CustomerAccountService>()
            .AddScoped<InspectionService>()
            .AddScoped<StaffService>()
            .AddScoped<DashboardService>();
    }
}
