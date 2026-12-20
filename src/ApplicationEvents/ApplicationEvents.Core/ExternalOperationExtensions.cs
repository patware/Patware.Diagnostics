using System.Runtime.CompilerServices;

using Microsoft.Extensions.Logging;

namespace Patware.Diagnostics.ApplicationEvents;

/// <summary>
/// Observes explicitly supplied external operations and their normal completion.
/// </summary>
public static class ExternalOperationExtensions
{
    /// <summary>
    /// Observes an external operation that does not accept cancellation.
    /// </summary>
    /// <typeparam name="T">The operation's result type.</typeparam>
    /// <param name="logger">The logger receiving diagnostic events.</param>
    /// <param name="operationAsync">The operation to invoke.</param>
    /// <param name="externalName">The non-sensitive logical dependency name.</param>
    /// <param name="operationName">
    /// The logical operation name, defaulting to the calling member.
    /// </param>
    /// <param name="cancellationToken">Caller cancellation.</param>
    /// <param name="operationId">The attempt identifier, or null to generate one.</param>
    /// <param name="timeout">The cooperative cancellation budget, or null for none.</param>
    /// <returns>The original result returned by the operation.</returns>
    /// <remarks>
    /// <para>
    /// The parameterless delegate cannot receive the helper's cancellation token.
    /// Caller cancellation prevents invocation when already requested, but cannot
    /// interrupt an operation that has started. A deadline cannot forcibly stop it.
    /// Prefer the token-taking overload when cancellation or timeout matters.
    /// </para>
    /// <para>
    /// The default operation name identifies the calling member, not the method
    /// invoked inside the delegate. Emits 203 before invocation and 214 when
    /// the delegate returns normally. Returned values are not inspected for
    /// business success.
    /// </para>
    /// <para>
    /// A null timeout imposes no additional deadline. Logging filters do not
    /// disable execution or timeout behavior. Logging-provider exceptions
    /// are not suppressed.
    /// </para>
    /// <para>
    /// The helper does not retry, cache results, select fallback, dispose
    /// returned resources, or change application mode.
    /// </para>
    /// </remarks>
    /// <example>
    /// Read stock through a client without cancellation support.
    /// The application supplies warehouseClient and productCode;
    /// GetAvailableQuantityAsync returns Task&lt;int&gt;.
    /// <code>
    /// int availableQuantity = await logger.RunExternalAsync(
    ///     () => warehouseClient.GetAvailableQuantityAsync(productCode),
    ///     externalName: "Warehouse",
    ///     operationName: "GetAvailableQuantity");
    /// </code>
    /// Returning zero stock still represents normal completion of the call.
    /// The application decides whether the available quantity satisfies an order.
    /// </example>
    public static Task<T> RunExternalAsync<T>(
        this ILogger logger,
        Func<Task<T>> operationAsync,
        string externalName = "UnspecifiedExternal",
        [CallerMemberName] string? operationName = null,
        string? operationId = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operationAsync);

        return RunExternalCoreAsync(
            logger,
            _ => operationAsync(),
            externalName,
            operationName ?? "UnknownOperation",
            operationId,
            timeout,
            cancellationToken);
    }

    /// <summary>
    /// Observes an external operation with optional cooperative timeout cancellation.
    /// </summary>
    /// <typeparam name="T">The operation's result type.</typeparam>
    /// <param name="logger">The logger receiving diagnostic events.</param>
    /// <param name="operationAsync">
    /// The operation, which should pass the supplied token to its dependency.
    /// </param>
    /// <param name="externalName">The non-sensitive logical dependency name.</param>
    /// <param name="operationName">
    /// The logical operation name, defaulting to the calling member.
    /// </param>
    /// <param name="cancellationToken">Caller cancellation or application shutdown.</param>
    /// <param name="operationId">The attempt identifier, or null to generate one.</param>
    /// <param name="timeout">A positive, finite cancellation budget, or null for none.</param>
    /// <returns>The original result returned by the operation.</returns>
    /// <remarks>
    /// <para>
    /// Emits 203 before invocation and 214 when the delegate returns normally.
    /// Returned values are not inspected for business success.
    /// </para>
    /// <para>
    /// Deadline cancellation emits 601 and rethrows the original exception.
    /// Caller cancellation takes precedence and does not emit 601.
    /// Other exceptions propagate without automatic classification.
    /// </para>
    /// <para>
    /// Timeout cancellation is cooperative. A delegate that ignores its token
    /// can complete after the requested deadline and still produce 214.
    /// </para>
    /// </remarks>
    /// <example>
    /// Request a price quote through a cancellable client.
    /// The application supplies the client, request values, and cancellation token;
    /// GetQuoteAsync returns Task&lt;PriceQuote&gt;.
    /// <code>
    /// PriceQuote quote = await logger.RunExternalAsync(
    ///     token => pricingClient.GetQuoteAsync(productCode, quantity, token),
    ///     externalName: "PricingService",
    ///     operationName: "GetQuote",
    ///     timeout: TimeSpan.FromSeconds(3),
    ///     cancellationToken: requestCancellationToken);
    /// </code>
    /// The deadline requests cancellation. The client must observe the supplied
    /// token for cancellation to interrupt its work.
    /// </example>
    public static Task<T> RunExternalAsync<T>(
        this ILogger logger,
        Func<CancellationToken, Task<T>> operationAsync,
        string externalName = "UnspecifiedExternal",
        [CallerMemberName] string? operationName = null,
        string? operationId = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operationAsync);

        return RunExternalCoreAsync(
            logger,
            operationAsync,
            externalName,
            operationName ?? "UnknownOperation",
            operationId,
            timeout,
            cancellationToken);
    }

    /// <summary>
    /// Observes an external operation that returns no value and does not
    /// accept a cancellation token.
    /// </summary>
    /// <param name="logger">The logger receiving diagnostic events.</param>
    /// <param name="operationAsync">The operation to invoke.</param>
    /// <param name="externalName">The non-sensitive logical dependency name.</param>
    /// <param name="operationName">
    /// The logical operation name, defaulting to the calling member.
    /// </param>
    /// <param name="operationId">
    /// The attempt identifier, or null to generate one.
    /// </param>
    /// <param name="timeout">
    /// A positive, finite cancellation budget, or null for none.
    /// </param>
    /// <param name="cancellationToken">Caller cancellation.</param>
    /// <returns>A task representing the observed operation.</returns>
    /// <exception cref="ArgumentNullException">
    /// The logger, operation delegate, or external name is null.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// A logical name or supplied identifier is empty or whitespace.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The timeout is nonpositive or exceeds the supported timer range.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// Caller cancellation was already requested, or the operation
    /// reports cancellation.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Emits 203 before invoking the delegate and 214 after normal completion.
    /// Completion does not establish that remote side effects have been
    /// committed or that a business outcome was successful.
    /// </para>
    /// <para>
    /// Caller cancellation prevents invocation when already requested.
    /// The delegate cannot receive the helper's cancellation token, so neither
    /// caller cancellation nor the deadline can interrupt it through this helper.
    /// Prefer the token-taking overload when cancellation or timeout matters.
    /// </para>
    /// <para>
    /// The operation name defaults to the calling member, not the method
    /// invoked inside the delegate.
    /// </para>
    /// <para>
    /// Execution uses the same observation path as result-returning operations
    /// so event ordering, correlation, and exception handling remain consistent.
    /// Logging filters do not disable execution. Logging-provider exceptions
    /// are not suppressed.
    /// </para>
    /// <para>
    /// The helper does not retry, select fallback, or change application mode.
    /// </para>
    /// </remarks>
    /// <example>
    /// Upload a document through a legacy client without cancellation support.
    /// The application supplies the client and document;
    /// UploadAsync returns Task without a result.
    /// <code>
    /// await logger.RunExternalAsync(
    ///     () => documentClient.UploadAsync(documentName, documentBytes),
    ///     externalName: "DocumentArchive",
    ///     operationName: "UploadDocument");
    /// </code>
    /// Normal completion has the meaning defined by the client contract.
    /// It does not necessarily establish that indexing or downstream
    /// processing has finished.
    /// </example>
    public static Task RunExternalAsync(
        this ILogger logger,
        Func<Task> operationAsync,
        string externalName = "UnspecifiedExternal",
        [CallerMemberName] string? operationName = null,
        string? operationId = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operationAsync);

        return RunExternalCoreAsync(
            logger,
            async _ =>
            {
                await operationAsync().ConfigureAwait(false);
                return true;
            },
            externalName,
            operationName ?? "UnknownOperation",
            operationId,
            timeout,
            cancellationToken);
    }

    /// <summary>
    /// Observes an external operation that returns no value, with optional
    /// cooperative timeout cancellation.
    /// </summary>
    /// <param name="logger">The logger receiving diagnostic events.</param>
    /// <param name="operationAsync">
    /// The operation, which should pass the supplied token to its dependency.
    /// </param>
    /// <param name="externalName">The non-sensitive logical dependency name.</param>
    /// <param name="operationName">
    /// The logical operation name, defaulting to the calling member.
    /// </param>
    /// <param name="operationId">
    /// The attempt identifier, or null to generate one.
    /// </param>
    /// <param name="timeout">
    /// A positive, finite cancellation budget, or null for none.
    /// </param>
    /// <param name="cancellationToken">
    /// Caller cancellation or application shutdown.
    /// </param>
    /// <returns>A task representing the observed operation.</returns>
    /// <exception cref="ArgumentNullException">
    /// The logger, operation delegate, or external name is null.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// A logical name or supplied identifier is empty or whitespace.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The timeout is nonpositive or exceeds the supported timer range.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// Cancellation is observed by the operation or was already requested.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Emits 203 before invoking the delegate and 214 after normal completion.
    /// Completion does not establish that remote side effects have been
    /// committed or that a business outcome was successful.
    /// </para>
    /// <para>
    /// Deadline cancellation emits 601 and rethrows the original exception.
    /// Caller cancellation takes precedence and does not emit 601.
    /// Other exceptions propagate without automatic classification.
    /// </para>
    /// <para>
    /// Timeout cancellation is cooperative. A delegate that ignores its token
    /// can complete after the requested deadline and still produce 214.
    /// A null timeout imposes no additional deadline.
    /// </para>
    /// <para>
    /// The operation name defaults to the calling member, not the method
    /// invoked inside the delegate.
    /// </para>
    /// <para>
    /// Execution uses the same observation path as result-returning operations
    /// so event ordering, correlation, and exception handling remain consistent.
    /// Logging filters do not disable execution. Logging-provider exceptions
    /// are not suppressed.
    /// </para>
    /// <para>
    /// The helper does not retry, select fallback, or change application mode.
    /// </para>
    /// </remarks>
    /// <example>
    /// Publish an order message through a cancellable messaging client.
    /// The application supplies the publisher, message, and shutdown token;
    /// PublishAsync returns Task without a result.
    /// <code>
    /// await logger.RunExternalAsync(
    ///     token => publisher.PublishAsync(orderSubmitted, token),
    ///     externalName: "OrderMessageBroker",
    ///     operationName: "PublishOrderSubmitted",
    ///     timeout: TimeSpan.FromSeconds(5),
    ///     cancellationToken: stoppingToken);
    /// </code>
    /// Completion describes the publish call, not processing by a consumer.
    /// A timeout does not prove that the broker rejected the message.
    /// Retry and duplicate-prevention decisions remain application responsibilities.
    /// </example>
    public static Task RunExternalAsync(
        this ILogger logger,
        Func<CancellationToken, Task> operationAsync,
        string externalName = "UnspecifiedExternal",
        [CallerMemberName] string? operationName = null,
        string? operationId = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operationAsync);

        return RunExternalCoreAsync(
            logger,
            async token =>
            {
                await operationAsync(token).ConfigureAwait(false);
                return true;
            },
            externalName,
            operationName ?? "UnknownOperation",
            operationId,
            timeout,
            cancellationToken);
    }


    /// <summary>
    /// Executes the operation with shared observation and cancellation behavior.
    /// </summary>
    /// <typeparam name="T">The operation's result type.</typeparam>
    /// <param name="logger">The logger receiving diagnostic events.</param>
    /// <param name="externalName">The non-sensitive logical dependency name.</param>
    /// <param name="operationName">The non-sensitive logical operation name.</param>
    /// <param name="timeout">A positive, finite cancellation budget.</param>
    /// <param name="operationAsync">
    /// The operation, which must use the supplied cancellation token.
    /// </param>
    /// <param name="cancellationToken">Caller cancellation or application shutdown.</param>
    /// <param name="operationId">
    /// The attempt identifier, or null to generate one.
    /// </param>
    /// <returns>The original result returned by the operation.</returns>
    /// <exception cref="ArgumentNullException">
    /// A required reference argument is null.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// A logical name or supplied identifier is empty or whitespace.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The timeout is nonpositive or exceeds the supported timer range.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// Cancellation is observed by the operation or was already requested.
    /// </exception>
    private static async Task<T> RunExternalCoreAsync<T>(
        ILogger logger,
        Func<CancellationToken, Task<T>> operationAsync,
        string externalName,
        string operationName,
        string? operationId,
        TimeSpan? timeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentException.ThrowIfNullOrWhiteSpace(externalName);
        ArgumentException.ThrowIfNullOrWhiteSpace(operationName);
        ArgumentNullException.ThrowIfNull(operationAsync);

        if (timeout is TimeSpan budget && (
            budget <= TimeSpan.Zero
            || budget > TimeSpan.FromMilliseconds(uint.MaxValue - 1d)))
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be null or positive and within the supported timer range.");
        }

        if (operationId is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        }

        cancellationToken.ThrowIfCancellationRequested();

        operationId ??= Guid.NewGuid().ToString("N");

        T result;

        logger.External.Calling(externalName, operationName, operationId);

        if (timeout is TimeSpan timeoutBudget)
        {
            using CancellationTokenSource deadline = new();
            using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);


            deadline.CancelAfter(timeoutBudget);

            try
            {
                result = await operationAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex)
                when (!cancellationToken.IsCancellationRequested
                      && deadline.IsCancellationRequested)
            {
                logger.External.OperationTimedOut(
                    externalName,
                    operationName,
                    operationId,
                    timeoutBudget.TotalMilliseconds,
                    ex);

                throw;
            }
        }
        else
        {
            result = await operationAsync(cancellationToken).ConfigureAwait(false);
        }

        logger.External.CallCompleted(externalName, operationName, operationId);

        return result;
    }
}