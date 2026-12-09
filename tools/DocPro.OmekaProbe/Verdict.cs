namespace DocPro.OmekaProbe;

internal enum Verdict
{
    /// <summary>The assumption baked into <c>OmekaSPublishingTarget</c> holds on this instance.</summary>
    Pass,

    /// <summary>The assumption is wrong. The target has a real bug against this instance.</summary>
    Fail,

    /// <summary>Holds, but with a caveat worth reading — or could not be proven without writing.</summary>
    Warn,

    /// <summary>Raw observation, no assumption attached. Read the dump.</summary>
    Info,

    /// <summary>Could not be checked (missing module, empty instance) — not evidence either way.</summary>
    Skip,
}
