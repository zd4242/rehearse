namespace Rehearse.Enums;

public enum AppUpdateMode
{
    /// <summary>Checks on its own and quietly downloads small updates; larger ones ask first.</summary>
    Automatic,

    /// <summary>Checks on its own and says when an update is out; downloads only when asked.</summary>
    NotifyOnly,

    /// <summary>Never checks on its own.</summary>
    Off
}
