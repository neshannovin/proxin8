namespace FlowProxy.Core.Models;

/// <summary>Supported proxy transport protocols.</summary>
public enum ProxyScheme
{
    /// <summary>HTTP proxy.</summary>
    Http,
    /// <summary>HTTPS proxy.</summary>
    Https,
    /// <summary>SOCKS4 proxy.</summary>
    Socks4,
    /// <summary>SOCKS5 proxy.</summary>
    Socks5
}

/// <summary>Lifecycle state of a proxy in the pool.</summary>
public enum ProxyState
{
    /// <summary>Newly ingested, not yet validated.</summary>
    New,
    /// <summary>Currently undergoing validation.</summary>
    Testing,
    /// <summary>Passed validation and meets the ready score threshold.</summary>
    Ready,
    /// <summary>Temporarily cooling down after a lease.</summary>
    Cooling,
    /// <summary>Permanently burned due to repeated block/challenge events.</summary>
    Burned,
    /// <summary>Failed validation or dead.</summary>
    Dead
}

/// <summary>Detected anonymity level of a proxy.</summary>
public enum AnonymityLevel
{
    /// <summary>Not yet determined.</summary>
    Unknown,
    /// <summary>Exposes client IP or proxy headers transparently.</summary>
    Transparent,
    /// <summary>Hides client IP but reveals proxy headers.</summary>
    Anonymous,
    /// <summary>Hides both client IP and proxy presence.</summary>
    Elite
}

/// <summary>Autonomous System Number classification.</summary>
public enum AsnType
{
    /// <summary>Unknown network type.</summary>
    Unknown,
    /// <summary>Hosting or datacenter provider.</summary>
    Datacenter,
    /// <summary>Residential ISP.</summary>
    Isp,
    /// <summary>Mobile carrier network.</summary>
    Mobile
}

/// <summary>Browser engine mode.</summary>
public enum EngineKind
{
    /// <summary>Engine A: Standard Chromium isolated context.</summary>
    A,
    /// <summary>Engine B: Hardened Chromium with extra stealth flags and fingerprint injection.</summary>
    B
}

/// <summary>Execution status of a flow run.</summary>
public enum RunStatus
{
    /// <summary>Queued for execution.</summary>
    Queued,
    /// <summary>Currently executing.</summary>
    Running,
    /// <summary>Paused by user.</summary>
    Paused,
    /// <summary>Completed all stages successfully.</summary>
    Succeeded,
    /// <summary>Failed during execution.</summary>
    Failed,
    /// <summary>Cancelled by user or watchdog.</summary>
    Cancelled
}

/// <summary>Classified failure reason for retry and lifecycle decisions.</summary>
public enum ErrorClass
{
    /// <summary>No error.</summary>
    None,
    /// <summary>Network or proxy socket timeout.</summary>
    NetTimeout,
    /// <summary>Network connection reset or closed unexpectedly.</summary>
    NetReset,
    /// <summary>DNS resolution failure.</summary>
    DnsFail,
    /// <summary>Proxy authentication required or rejected.</summary>
    ProxyAuth,
    /// <summary>Page navigation timed out.</summary>
    NavTimeout,
    /// <summary>Target element selector could not be resolved.</summary>
    SelectorNotFound,
    /// <summary>Click or interaction was intercepted by another element.</summary>
    ClickIntercepted,
    /// <summary>Target served a block/access-denied page.</summary>
    BlockPage,
    /// <summary>Target served a bot/CAPTCHA challenge.</summary>
    Challenge,
    /// <summary>Stage aborted due to onFail policy or assertion failure.</summary>
    StageAbort,
    /// <summary>Browser or worker process crashed or exceeded watchdog limits.</summary>
    Crash
}

/// <summary>Supported step actions inside a flow stage.</summary>
public enum StepType
{
    /// <summary>Click an element.</summary>
    Click,
    /// <summary>Type text into an input element with human-like cadence.</summary>
    Type,
    /// <summary>Hover over an element.</summary>
    Hover,
    /// <summary>Wait for a duration floor.</summary>
    Wait,
    /// <summary>Wait until an element appears and is enabled.</summary>
    WaitFor,
    /// <summary>Wait until an element disappears.</summary>
    WaitGone,
    /// <summary>Scroll the page naturally.</summary>
    Scroll,
    /// <summary>Extract text or attribute from an element.</summary>
    Extract,
    /// <summary>Assert an element or text condition.</summary>
    Assert
}

/// <summary>Action to take when a stage fails.</summary>
public enum StageFailAction
{
    /// <summary>Abort the entire run.</summary>
    Abort,
    /// <summary>Skip this stage and attempt the next stage.</summary>
    SkipStage,
    /// <summary>Continue despite the failure.</summary>
    Continue
}
