using ArchitectPortal.Domain.Abstractions;

namespace ArchitectPortal.Web.Infrastructure;

/// <summary>
/// Stands in until an SMS gateway is chosen. Replace the registration in Program.cs with a class that calls the
/// gateway. Until then customers sign in with a code issued at the counter.
/// </summary>
public class NoGatewaySmsSender : ISmsSender
{
    private readonly IHostEnvironment _env;
    private readonly ILogger<NoGatewaySmsSender> _log;

    public NoGatewaySmsSender(IHostEnvironment env, ILogger<NoGatewaySmsSender> log)
    {
        _env = env;
        _log = log;
    }

    public Task SendAsync(string phone, string text, CancellationToken ct = default)
    {
        if (_env.IsDevelopment())
        {
            _log.LogInformation("SMS to {Phone}: {Text}", phone, text);
        }
        else
        {
            _log.LogWarning("No SMS gateway is set up, so a sign-in code was not sent");
        }

        return Task.CompletedTask;
    }
}
