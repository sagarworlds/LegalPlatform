using MassTransit;
using MassTransit.Testing;

namespace ServiceEndpoints.Tests.Support;

public static class HarnessExtensions
{
    /// <summary>
    /// Publishes <paramref name="message"/> and waits until that exact message has been consumed, successfully or not.
    /// <c>ITestHarness.InactivityTask</c> is not a substitute: it is a single task that stays completed after the first idle
    /// period, so awaiting it again returns at once and the assertions race the consumers.
    /// </summary>
    public static async Task PublishAndWaitAsync<T>(this ITestHarness harness, T message) where T : class
    {
        Guid? messageId = null;
        await harness.Bus.Publish(message, Pipe.Execute<PublishContext<T>>(context => messageId = context.MessageId));

        if (!await harness.Consumed.Any<T>(received => received.Context.MessageId == messageId))
        {
            throw new TimeoutException($"{typeof(T).Name} {messageId} was not consumed within the harness timeout.");
        }
    }
}
