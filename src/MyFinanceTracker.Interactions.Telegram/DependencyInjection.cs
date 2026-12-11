using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MyFinanceTracker.Common.Notifications;
using Telegram.Bot;

namespace MyFinanceTracker.Interactions.Telegram;

public static class DependencyInjection
{
    public static IServiceCollection AddTelegramInteractions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<TelegramInteractionOptions>()
            .Bind(configuration.GetSection(TelegramInteractionOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddHttpClient("tg_bot_client")
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                ConnectTimeout = TimeSpan.FromSeconds(10)
            })
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan)
            .AddTypedClient<ITelegramBotClient>((httpClient, sp) =>
            {
                var opts = sp.GetRequiredService<IOptions<TelegramInteractionOptions>>().Value;
                var inner = new TelegramBotClient(opts.Token, httpClient);

                return new ResilientTelegramBotClient(
                    inner,
                    sp.GetRequiredService<TimeProvider>(),
                    sp.GetRequiredService<ILogger<ResilientTelegramBotClient>>());
            });

        services.AddTransient<ITelegramMessageSender, TelegramMessageSender>();

        services.AddHostedService<TelegramInteractionWorker>();

        services.AddTransient<INotificationHandler<OutboxSyncNotification.MessageMovedToDeadLetter>, TelegramNotificationHandler>();
        services.AddTransient<INotificationHandler<OutboxSyncNotification.SyncFailed>, TelegramNotificationHandler>();

        return services;
    }
}
