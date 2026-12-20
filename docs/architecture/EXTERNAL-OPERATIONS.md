# External operation events

External events describe explicit connection attempts and individual operation
failures. Applications emit these records at the boundary responsible for the
attempt; registration of ApplicationEvents does not automatically instrument
every dependency client.

| Event                                               | Meaning                                                                                                   |
|-----------------------------------------------------|-----------------------------------------------------------------------------------------------------------|
| [201 — External_Connecting](../events/Event_201.md) | An explicit connection establishment or acquisition attempt is beginning.                                 |
| [202 — External_Connected](../events/Event_202.md)  | The connection API reported successful establishment or acquisition.                                      |
| [502 — External_AuthenticationFailed](../events/Event_502.md)                 | The dependency rejected authentication for the attempt.                                                   |
| [503 — External_AuthorizationFailed](../events/Event_503.md)                  | The dependency denied permission for the operation.                                                       |
| [601 — External_OperationTimedOut](../events/Event_601.md)                    | The operation exceeded its timeout budget.                                                                |
| [602 — External_ServiceUnavailable](../events/Event_602.md)                   | The caller observed that the dependency could not serve the operation because of an availability failure. |

User cancellation and application shutdown are neither timeouts nor
availability failures.

Do not emit both [601](../events/Event_601.md) and [602](../events/Event_602.md) merely to describe the same timeout. Event [602](../events/Event_602.md)
does not establish that the dependency is unavailable to every caller.

## Structured properties

| Property            | Events             | Meaning                                                       |
|---------------------|--------------------|---------------------------------------------------------------|
| ExternalName        | [201](../events/Event_201.md), [202](../events/Event_202.md), [502](../events/Event_502.md), [503](../events/Event_503.md), [601](../events/Event_601.md), [602](../events/Event_602.md) | Stable logical dependency name.                               |
| OperationName       | [201](../events/Event_201.md), [202](../events/Event_202.md), [502](../events/Event_502.md), [503](../events/Event_503.md), [601](../events/Event_601.md), [602](../events/Event_602.md) | Stable logical operation name.                                |
| OperationId         | [201](../events/Event_201.md), [202](../events/Event_202.md), [502](../events/Event_502.md), [503](../events/Event_503.md), [601](../events/Event_601.md), [602](../events/Event_602.md) | Identifier of one attempt; retries use different identifiers. |
| TimeoutMilliseconds | [601](../events/Event_601.md)                | Configured timeout budget, not measured elapsed time.         |
| ReasonCode          | [502](../events/Event_502.md), [503](../events/Event_503.md), [602](../events/Event_602.md)      | Stable application-defined failure classification.            |

The four failure events use the logging exception channel. Events [201](../events/Event_201.md) and [202](../events/Event_202.md)
have no exception argument.

Event [601](../events/Event_601.md) requires the original timeout exception. Events [502](../events/Event_502.md), [503](../events/Event_503.md), and [602](../events/Event_602.md)
accept null for normal failure results. For authentication and authorization
failures, exception messages and nested details must also be appropriate for
the logging destination. Do not manufacture an exception solely for logging.

These event identifiers are library identifiers, not HTTP status codes.
Classify outcomes from the dependency contract rather than matching the
event number to a protocol status number.

Use a logging scope or trace to associate several attempts with a larger
logical operation.

## Connection establishment versus operations

Emit [201](../events/Event_201.md) immediately before invoking an API whose purpose is to establish or
acquire a connection. Emit [202](../events/Event_202.md) immediately after that API reports success,
before performing subsequent business operations. Use the same external name,
operation name, and operation identifier for the beginning and outcome.

Define success according to the API being observed: for example, opening a
transport connection, establishing an authenticated session, or acquiring an
open database connection from a pool. Acquiring a pooled connection does not
prove that a new physical connection was created. A transport connection alone
does not prove application authentication or authorization.

An ordinary HTTP request or a call through an existing connection does not by
itself establish an explicit connection boundary. Do not emit [201](../events/Event_201.md)/[202](../events/Event_202.md) simply
because a dependency operation started and returned successfully.

Keep connection establishment inside its own `try` block. Place beginning
logging before that block and success logging after its failure handler, so
logging exceptions are not misclassified as connection failures. Failure
handlers must rethrow, return, or otherwise branch away from the success event.
Business operations belong outside the connection catch: a failed command
after connection success is not failure to establish that connection.

```mermaid
flowchart LR
    connecting["201 — External_Connecting"] --> connected["202 — External_Connected"]
    connecting --> authentication["502 — AuthenticationFailed"]
    connecting --> authorization["503 — AuthorizationFailed"]
    connecting --> timeout["601 — OperationTimedOut"]
    connecting --> unavailable["602 — ServiceUnavailable"]
```

Failure branches apply only when the connection attempt establishes that
outcome. Events [502](../events/Event_502.md), [503](../events/Event_503.md), [601](../events/Event_601.md), and [602](../events/Event_602.md) can also describe other external
operations without a preceding [201](../events/Event_201.md). These branches are not an exhaustive
classification of every possible connection error; do not relabel an unrelated
exception as service unavailability.

Cancellation, process termination, or an unclassified failure can leave [201](../events/Event_201.md)
without a corresponding catalog outcome. Missing [202](../events/Event_202.md) does not by itself prove
unavailability. Logging filters and delivery also affect the visible sequence:
[201](../events/Event_201.md)/[202](../events/Event_202.md) use Information, so a Warning minimum level excludes them while
retaining the applicable Warning and Error failure events.

Successful connection establishment does not guarantee future operation success
or continued connection availability. It does not automatically justify
[204 — Application_InNormalMode](../events/Event_204.md). Application mode
transitions remain separate decisions based on actual functionality and recovery.

## Connection observation helper

`ConnectExternalAsync` is an opt-in Core extension on `ILogger`. It wraps only
the connection delegate, supplying a cancellation token and emitting correlated
[201](../events/Event_201.md)/[202](../events/Event_202.md) records. It returns a `Task`, not an operation identifier or connection.
Import `Patware.Diagnostics.ApplicationEvents` to use it.

This example assumes an existing logger, validated endpoint, and application
shutdown token:

```csharp
using System.Net.WebSockets;
using Patware.Diagnostics.ApplicationEvents;

using ClientWebSocket socket = new();
string operationId = Guid.NewGuid().ToString("N");

await logger.ConnectExternalAsync(
    externalName: "WebSocketEcho",
    operationName: "OpenWebSocket",
    timeout: TimeSpan.FromSeconds(10),
    connectAsync: token => socket.ConnectAsync(endpoint, token),
    cancellationToken: shutdownToken,
    operationId: operationId);

// Business operations and graceful connection cleanup belong here.
```

Omitting `operationId`, or passing null, generates an identifier for the attempt.
Supply one before invocation when caller failure or cleanup diagnostics must use
the same `OperationId`. Use a fresh identifier for every retry. The helper rejects
empty or whitespace identifiers.

The delegate must pass its supplied token to the connection API. The positive,
finite timeout requests cancellation; it cannot forcibly stop code that ignores
the token. Normal delegate completion is treated as success, even if cancellation
was requested but ignored. The helper does not abandon a still-running delegate.

| Outcome | Helper behavior |
| --- | --- |
| Delegate completes successfully | Emit [202](../events/Event_202.md) after [201](../events/Event_201.md). |
| Delegate throws cancellation after the deadline, without caller cancellation | Emit [601](../events/Event_601.md) with the configured budget and original exception, then rethrow. |
| Caller cancellation | Propagate cancellation without [601](../events/Event_601.md); an already-canceled call emits no beginning event. |
| Other delegate exception | Propagate unchanged without inferred [502](../events/Event_502.md), [503](../events/Event_503.md), or [602](../events/Event_602.md). |

When both caller cancellation and the deadline have been requested, caller
cancellation takes precedence in timeout classification. The helper does not
convert timeout cancellation into `TimeoutException`.

Do not also emit manual [201](../events/Event_201.md)/[202](../events/Event_202.md) around the same attempt. Logging filters control
records, not execution or timeout behavior. Logging-provider exceptions are not
suppressed. The application retains ownership of connection resources, cleanup,
failure classification, retries, user messages, fallback, and application mode.

## SampleConsole WebSocket demonstration

Run from the repository root:

```powershell
dotnet run --project ./SampleApplications/SampleConsole
```

Press **E** for the optional Echo connection demonstration. The default endpoint
is `wss://ws.postman-echo.com/raw`. No connection is attempted until E is pressed.
The demonstration establishes a WebSocket handshake and then closes the connection;
it does not send a message or receive an echo. Event [202](../events/Event_202.md) confirms the handshake.

Override the endpoint at startup when using another server:

```powershell
dotnet run --project ./SampleApplications/SampleConsole -- `
  --Samples:WebSocket:Endpoint=ws://localhost:5000/echo
```

The override assumes a WebSocket server is listening at the selected address;
SampleConsole does not start one. The default public endpoint requires internet
access and may be unavailable or blocked by local network policy. Automated tests
must not depend on that endpoint.

At startup, the `WebSocketEcho` configuration is validated once:

| Configuration | Events | Sample policy |
| --- | --- | --- |
| Absolute ws:// or wss:// URI with a host | [110](../events/Event_110.md) → [111](../events/Event_111.md) → [112](../events/Event_112.md) | Accept the endpoint for subsequent E commands. |
| Invalid endpoint | [110](../events/Event_110.md) → [506](../events/Event_506.md) → [507](../events/Event_507.md) | Disable Echo attempts and retain the other sample features. |
| Setting absent | Validate the built-in default | No configuration loading failure. |

Validation establishes the declared URI rules, not DNS resolution, connectivity,
or remote service health. The raw setting value is not included in validation
events. Restart the application to change the accepted endpoint.

Each E command creates a new client and operation identifier. Connection success
produces [201](../events/Event_201.md) → [202](../events/Event_202.md). A cooperative connection deadline produces [201](../events/Event_201.md) → [601](../events/Event_601.md). Other
WebSocket failures are handled by the sample without assuming a specific catalog
classification. Exception details are available at Debug where configured.

The connection budget is ten seconds. Cleanup has a separate three-second budget;
cleanup failures do not invalidate [202](../events/Event_202.md) or become connection failure events. The
console awaits this demonstration, temporarily pausing keyboard commands. Ctrl+C
still requests host shutdown and cancels the connection or cleanup. The example
does not emit application-mode changes.

## Cached fallback example

These samples simulate operation results through `SimulatedProductService.FetchAsync`,
not connection establishment. They do not emit [201](../events/Event_201.md)/[202](../events/Event_202.md) around a refresh. Their
failure and recovery flows remain independent of the connection relationship above.

The samples provide five dependency modes:

| Mode                   | Outcome                                                    |
|------------------------|------------------------------------------------------------|
| Available              | Returns fresh values.                                      |
| Unresponsive           | Waits until timeout; emits [601](../events/Event_601.md).                            |
| Unavailable            | Immediately reports unavailability; emits [602](../events/Event_602.md).             |
| AuthenticationRejected | Immediately rejects application authentication; emits [502](../events/Event_502.md). |
| AuthorizationDenied    | Immediately denies the operation; emits [503](../events/Event_503.md).               |

The Worker checks persistent switches in this order:

1. `authentication-failed.txt`
2. `authorization-denied.txt`
3. `unavailable.txt`
4. `degraded.txt`

The first existing switch selects the request behavior. Remove all four
switches to allow recovery. Paths are relative to the current working
directory and are logged at startup. Changes affect subsequent requests.

```mermaid
flowchart TD
    A[Refresh requested] --> B{Operation result}
    B -->|Authentication rejected| N[502: AuthenticationFailed]
    B -->|Authorization denied| Z[503: AuthorizationFailed]
    B -->|Timeout| T[601: OperationTimedOut]
    B -->|Unavailable| U[602: ServiceUnavailable]
    N --> D{Already degraded?}
    Z --> D
    T --> D
    U --> D
    D -->|No| E[401: InDegradedMode]
    D -->|Yes| F[Retain cached values]
    E --> F
    B -->|Success| G[Update cached values]
    G --> H{Previously degraded?}
    H -->|Yes| I[204: InNormalMode]
    H -->|No| J[Continue normal operation]
    B -->|Shutdown cancellation| K[Stop without failure or mode events]
```

The authentication and authorization simulations represent the application
calling its dependency. Cached fallback demonstrates continued use of
application-owned sample prices.

Real applications must apply their own authorization and data-access policy
to cached data. A dependency rejection does not authorize serving protected
data from a cache.

Changing between failure kinds does not establish recovery and does not
repeat event [401](../events/Event_401.md). A successful refresh establishes recovery and emits [204](../events/Event_204.md).

## Interpretation

A timeout means the caller did not obtain a result within its budget.
It does not prove that the remote operation stopped or had no side effects.

Events [502](../events/Event_502.md)/[503](../events/Event_503.md) use Warning; events [601](../events/Event_601.md)/[602](../events/Event_602.md) use Error. Alerting decisions
should consider persistence, frequency, dependency importance,
and application impact.

Report the failure once at the boundary responsible for the dependency
operation. Avoid reporting the same failure again at each calling layer.

These event methods only emit diagnostic records. They do not establish
connections or implement timeouts, retries, caching, circuit breakers, or
application mode changes. The separately named `ConnectExternalAsync` helper
explicitly orchestrates observation and cooperative timeout cancellation.

Authentication failures, authorization failures, invalid requests, business
rejections, and local circuit-breaker rejections must not automatically
be classified as service unavailability.

The samples use these reason codes:

| Event | ReasonCode |
|---|---|
| [502](../events/Event_502.md) — AuthenticationFailed | `AuthenticationRejected` |
| [503](../events/Event_503.md) — AuthorizationFailed | `PermissionDenied` |
| [602](../events/Event_602.md) — ServiceUnavailable | `ServiceUnavailable` |

Applications should document a small stable vocabulary for any additional
reason codes.

Switching from timeout failures to unavailable results does not establish
recovery. The application remains degraded until a successful refresh.

See the catalog entries for [201 — Connecting](../events/Event_201.md),
[202 — Connected](../events/Event_202.md),
[502 — AuthenticationFailed](../events/Event_502.md),
[503 — AuthorizationFailed](../events/Event_503.md),
[601 — OperationTimedOut](../events/Event_601.md), and
[602 — ServiceUnavailable](../events/Event_602.md) for the complete contracts.

## External call observation helper

`RunExternalAsync` observes an explicitly supplied external operation.
It emits [203](../events/Event_203.md) before invocation and [214](../events/Event_214.md) when the delegate returns normally.
It returns the original value without interpreting business success.

```csharp
IReadOnlyList<ProductPrice> products = await logger.RunExternalAsync(
    token => SimulatedProductService.FetchAsync(mode, token),
    externalName: "ProductService",
    operationName: "FetchPrice",
    operationId: operationId,
    timeout: TimeSpan.FromSeconds(2),
    cancellationToken: stoppingToken);
```

This example assumes an existing logger, captured simulation mode,
attempt identifier, and application shutdown token.

Only the delegate is required. The dependency name defaults to
`UnspecifiedExternal`; the operation name defaults to the calling member.
Supply explicit names when stable dependency identification matters.

An omitted timeout adds no deadline. A supplied timeout requests cooperative
cancellation through the delegate's token. The tokenless overload cannot
pass that token into the dependency.

Deadline cancellation emits [601](../events/Event_601.md) and rethrows the original exception.
Caller cancellation does not emit [601](../events/Event_601.md). Other exceptions propagate without
automatic authentication, authorization, or availability classification.

The sample applications recognize their own simulated exceptions and emit
[502](../events/Event_502.md), [503](../events/Event_503.md), or [602](../events/Event_602.md) at the application boundary. They retain responsibility
for cache preservation and application-mode transitions.

Do not manually duplicate [203](../events/Event_203.md), [214](../events/Event_214.md), or the helper's timeout event around
the same attempt. Logging filters do not disable operation execution.

RunExternalAsync accepts operations returning either `Task` or `Task<T>`, with
or without a cancellation-token parameter. Result-returning overloads
preserve the original value. All overloads emit [203](../events/Event_203.md) before invocation
and [214](../events/Event_214.md) after normal completion.

### Choosing an overload

These examples use illustrative application clients. The client methods, domain types,
and variables are supplied by your application; they are not part of Patware.Diagnostics.
Import Patware.Diagnostics.ApplicationEvents to access the extensions.

| Operation                                 | Delegate                           | Example                             |
|-------------------------------------------|------------------------------------|-------------------------------------|
| Returns data; no cancellation support     | `Func<Task<T>>`                    | Read warehouse stock                |
| Returns data; accepts cancellation        | `Func<CancellationToken, Task<T>>` | Request a price quote               |
| Returns no value; no cancellation support | `Func<Task>`                       | Upload to a legacy document archive |
| Returns no value; accepts cancellation    | `Func<CancellationToken, Task>`    | Publish an order message            |

### Return a value, without cancellation support

An older warehouse SDK exposes:

```csharp
// Warehouse client API:
// Task<int> GetAvailableQuantityAsync(string productCode);

int availableQuantity = await logger.RunExternalAsync(
    () => warehouseClient.GetAvailableQuantityAsync(productCode),
    externalName: "Warehouse",
    operationName: "GetAvailableQuantity");

if (availableQuantity < requestedQuantity)
{
    return OrderResult.InsufficientStock();
}
```

Expected events: [203](../events/Event_203.md) → [214](../events/Event_214.md) when the client returns normally.

Returning zero stock is still a completed external call. The helper does not classify insufficient stock as an external failure.

I would omit timeout here: the delegate has no way to pass the helper’s cancellation token to the SDK.

### Return a value, with cancellation support

A pricing client accepts cancellation and returns a quote:

```csharp
// Pricing client API:
// Task<PriceQuote> GetQuoteAsync(
//     string productCode,
//     int quantity,
//     CancellationToken cancellationToken);

PriceQuote quote = await logger.RunExternalAsync(
    token => pricingClient.GetQuoteAsync(
        productCode,
        quantity,
        token),
    externalName: "PricingService",
    operationName: "GetQuote",
    timeout: TimeSpan.FromSeconds(3),
    cancellationToken: requestCancellationToken);

return quote;
```

The helper passes a token combining caller cancellation and its deadline.

- Normal completion: [203](../events/Event_203.md) → [214](../events/Event_214.md), returning the original quote.
- Observed deadline cancellation: [203](../events/Event_203.md) → [601](../events/Event_601.md), then rethrow.
- Caller cancellation: [203](../events/Event_203.md), then propagation without [601](../events/Event_601.md).
- An unrelated exception: [203](../events/Event_203.md), then propagation without automatic classification.

The timeout requests cancellation; it does not forcibly terminate the operation.

### No return value, without cancellation support

A legacy document-management client exposes an asynchronous upload method with no cancellation parameter:

```csharp
// Legacy document client API:
// Task UploadAsync(string documentName, byte[] content);

await logger.RunExternalAsync(
    () => documentClient.UploadAsync(documentName, documentBytes),
    externalName: "DocumentArchive",
    operationName: "UploadDocument");

logger.LogInformation("Document upload call completed.");
```

This uses the proposed `Func<Task>` overload. There is no need to manufacture a return value just to use the helper.

Expected events: [203](../events/Event_203.md) → [214](../events/Event_214.md) on normal completion.

What that completion establishes depends on the client’s contract: it might mean the archive accepted the document, rather than that indexing or downstream processing finished.

### No return value, with cancellation support

A messaging client publishes an order notification:

```csharp
// Message publisher API:
// Task PublishAsync(
//     OrderSubmitted message,
//     CancellationToken cancellationToken);

await logger.RunExternalAsync(
    token => publisher.PublishAsync(orderSubmitted, token),
    externalName: "OrderMessageBroker",
    operationName: "PublishOrderSubmitted",
    timeout: TimeSpan.FromSeconds(5),
    cancellationToken: stoppingToken);
```

This uses the proposed `Func<CancellationToken, Task>` overload.

Expected events are the same as the cancellable pricing example. Event [214](../events/Event_214.md) describes completion of the publish call, not processing by a consumer.

A timeout also does not prove the message was never accepted. The helper deliberately leaves retry and duplicate-prevention decisions to the application.

### When to supply operationId

Usually, let the helper generate it. Supply one when your own failure handling needs to reference the same attempt:

```csharp
string attemptId = Guid.NewGuid().ToString("N");

try
{
    await logger.RunExternalAsync(
        token => publisher.PublishAsync(orderSubmitted, token),
        externalName: "OrderMessageBroker",
        operationName: "PublishOrderSubmitted",
        operationId: attemptId,
        timeout: TimeSpan.FromSeconds(5),
        cancellationToken: stoppingToken);
}
catch (BrokerUnavailableException exception)
{
    // Illustrative client-specific exception that establishes unavailability.
    logger.External.ServiceUnavailable(
        externalName: "OrderMessageBroker",
        operationName: "PublishOrderSubmitted",
        operationId: attemptId,
        reasonCode: "BrokerUnavailable",
        exception: exception);

    throw;
}
```

Here the helper emits [203](../events/Event_203.md), and your explicit classification emits [602](../events/Event_602.md). Neither emits [214](../events/Event_214.md) on failure.

You can also omit operationName: it defaults to the enclosing caller’s member name, not the method called inside the lambda. For durable operational reporting, I’d generally supply both logical names explicitly, as these examples do.

## Shared sample simulation

The Blazor, Worker Service, and WPF samples use the non-packable
SampleApplications.Shared project for simulated dependency behavior,
product data, and explicit operation results.

The shared project has no dependency on Patware.Diagnostics. It does not
emit events, manage caches, impose timeouts, or track application mode.

Each application retains its controls, cancellation policy, cached fallback,
and event emission. This keeps the diagnostic flow visible in each sample
while ensuring that simulated dependency behavior is consistent.

Unavailable results are distinct from successful responses containing no
products. Timeout and shutdown cancellation continue to propagate to the
calling application for classification.
