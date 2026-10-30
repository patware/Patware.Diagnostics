using Microsoft.Extensions.Logging;

using Patware.Diagnostics.ApplicationEvents;

namespace ApplicationEvents.Core.Tests;

/// <summary>
/// Verifies observation of external operations that return no value.
/// </summary>
/// <remarks>
/// These tests exercise the non-generic overloads. Existing generic tests
/// continue to protect the shared execution path and overload selection
/// for result-returning operations.
/// </remarks>
[TestClass]
public sealed class ExternalVoidOperationExtensionsTests
{
    /// <summary>
    /// Verifies invocation, caller-name forwarding, and correlated events.
    /// </summary>
    /// <param name="acceptsToken">Whether the delegate accepts a token.</param>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task NormalCompletion_EmitsCorrelatedEvents(bool acceptsToken)
    {
        // Arrange
        RecordingLogger logger = new();
        int calls = 0;

        // Act
        if (acceptsToken)
        {
            await logger.RunExternalAsync(
                _ =>
                {
                    calls++;
                    return Task.CompletedTask;
                },
                externalName: "MessageBroker",
                operationId: "publish-001");
        }
        else
        {
            await logger.RunExternalAsync(
                () =>
                {
                    calls++;
                    return Task.CompletedTask;
                },
                externalName: "MessageBroker",
                operationId: "publish-001");
        }

        // Assert
        Assert.AreEqual(1, calls);
        Assert.HasCount(2, logger.Entries);
        Assert.AreEqual(203, logger.Entries[0].EventId.Id);
        Assert.AreEqual(214, logger.Entries[1].EventId.Id);

        foreach (RecordedLog entry in logger.Entries)
        {
            Assert.AreEqual("MessageBroker", (string)entry.Properties["ExternalName"]!);
            Assert.AreEqual(nameof(NormalCompletion_EmitsCorrelatedEvents), (string)entry.Properties["OperationName"]!);
            Assert.AreEqual("publish-001", (string)entry.Properties["OperationId"]!);
        }
    }

    /// <summary>
    /// Verifies preservation of synchronous and asynchronous delegate failures.
    /// </summary>
    /// <param name="acceptsToken">Whether the delegate accepts a token.</param>
    /// <param name="throwsSynchronously">
    /// Whether invocation throws before returning a task.
    /// </param>
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public async Task Failure_PreservesOriginalException(bool acceptsToken, bool throwsSynchronously)
    {
        // Arrange
        RecordingLogger logger = new();
        InvalidOperationException original = new("Simulated failure.");

        Func<Task> operation = () =>
        {
            if (throwsSynchronously)
            {
                throw original;
            }

            return Task.FromException(original);
        };

        // Act
        InvalidOperationException caught =
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
                acceptsToken
                    ? logger.RunExternalAsync(_ => operation())
                    : logger.RunExternalAsync(operation));

        // Assert
        Assert.AreSame(original, caught);
        Assert.HasCount(1, logger.Entries);
        Assert.AreEqual(203, logger.Entries[0].EventId.Id);
    }

    /// <summary>
    /// Verifies that pre-existing cancellation prevents either delegate
    /// from being invoked.
    /// </summary>
    /// <param name="acceptsToken">Whether the delegate accepts a token.</param>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task PreCanceledToken_PreventsInvocation(bool acceptsToken)
    {
        // Arrange
        RecordingLogger logger = new();
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        bool invoked = false;
        Func<Task> operation = () =>
        {
            invoked = true;
            return Task.CompletedTask;
        };

        // Act
        OperationCanceledException caught =
            await Assert.ThrowsExactlyAsync<OperationCanceledException>(() =>
                acceptsToken
                    ? logger.RunExternalAsync(
                        _ => operation(),
                        cancellationToken: cancellation.Token)
                    : logger.RunExternalAsync(
                        operation,
                        cancellationToken: cancellation.Token));

        // Assert
        Assert.IsFalse(invoked);
        Assert.AreEqual(cancellation.Token, caught.CancellationToken);
        Assert.HasCount(0, logger.Entries);
    }

    /// <summary>
    /// Verifies token forwarding and caller-cancellation classification.
    /// </summary>
    [TestMethod]
    public async Task CallerCancellation_DoesNotEmitTimeout()
    {
        // Arrange
        RecordingLogger logger = new();
        using CancellationTokenSource cancellation = new();
        OperationCanceledException original = new(cancellation.Token);
        CancellationToken receivedToken = default;

        // Act
        OperationCanceledException caught =
            await Assert.ThrowsExactlyAsync<OperationCanceledException>(() =>
                logger.RunExternalAsync(
                    token =>
                    {
                        receivedToken = token;
                        cancellation.Cancel();
                        return Task.FromException(original);
                    },
                    cancellationToken: cancellation.Token));

        // Assert
        Assert.AreEqual(cancellation.Token, receivedToken);
        Assert.AreSame(original, caught);
        Assert.HasCount(1, logger.Entries);
        Assert.AreEqual(203, logger.Entries[0].EventId.Id);
    }

    /// <summary>
    /// Verifies that the operation receives and observes deadline cancellation.
    /// </summary>
    [TestMethod]
    public async Task DeadlineCancellation_EmitsTimeoutWithoutCompletion()
    {
        // Arrange
        RecordingLogger logger = new();
        TimeSpan budget = TimeSpan.FromMilliseconds(25);
        OperationCanceledException? original = null;
        OperationCanceledException? caught = null;

        // Act
        try
        {
            await logger.RunExternalAsync(
                async token =>
                {
                    try
                    {
                        await Task.Delay(Timeout.InfiniteTimeSpan, token);
                    }
                    catch (OperationCanceledException exception)
                    {
                        original = exception;
                        throw;
                    }
                },
                operationId: "timeout-001",
                timeout: budget)
                .WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (OperationCanceledException exception)
        {
            caught = exception;
        }

        // Assert
        Assert.IsNotNull(original);
        Assert.AreSame(original, caught);
        Assert.HasCount(2, logger.Entries);
        Assert.AreEqual(203, logger.Entries[0].EventId.Id);
        Assert.AreEqual(601, logger.Entries[1].EventId.Id);
        Assert.AreSame(original, logger.Entries[1].Exception);
        Assert.AreEqual("timeout-001", (string)logger.Entries[1].Properties["OperationId"]!);
        Assert.AreEqual(budget.TotalMilliseconds, (double)logger.Entries[1].Properties["TimeoutMilliseconds"]!);
    }

    /// <summary>
    /// Verifies that disabling logging does not disable operation execution.
    /// </summary>
    /// <param name="acceptsToken">Whether the delegate accepts a token.</param>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task LoggingDisabled_StillInvokesOperation(bool acceptsToken)
    {
        // Arrange
        RecordingLogger logger = new(LogLevel.None);
        int calls = 0;

        Func<Task> operation = () =>
        {
            calls++;
            return Task.CompletedTask;
        };

        // Act
        if (acceptsToken)
        {
            await logger.RunExternalAsync(_ => operation());
        }
        else
        {
            await logger.RunExternalAsync(operation);
        }

        // Assert
        Assert.AreEqual(1, calls);
        Assert.HasCount(0, logger.Entries);
    }
}