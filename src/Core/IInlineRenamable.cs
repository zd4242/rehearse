namespace Rehearse.Core;

public interface IInlineRenamable
{
    bool IsRenaming { get; }
    string? EditingName { get; set; }
}
