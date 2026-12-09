using Rehearse.Features.Shared;
using Rehearse.Models;

namespace Rehearse.Tests;

public class LoopSectionNamingTests
{
    [Fact]
    public void FormatLooseAndGroupNamesAreCompactAndOneBased()
    {
        Assert.Equal("#1", LoopSectionNaming.FormatLooseSectionName(1));
        Assert.Equal("#12", LoopSectionNaming.FormatLooseSectionName(12));
        Assert.Equal("#1", LoopSectionNaming.FormatLooseSectionName(0));

        Assert.Equal("Group 1", LoopSectionNaming.FormatGroupName(1));
        Assert.Equal("Group 5", LoopSectionNaming.FormatGroupName(5));
    }

    [Fact]
    public void FormatGroupedSectionNameUsesSpaceOrDotBasedOnTrailingDigit()
    {
        Assert.Equal("Intro 1", LoopSectionNaming.FormatGroupedSectionName("Intro", 1));
        Assert.Equal("Chorus 4", LoopSectionNaming.FormatGroupedSectionName("Chorus", 4));
        Assert.Equal("pt 2.1", LoopSectionNaming.FormatGroupedSectionName("pt 2", 1));
        Assert.Equal("Group 5.3", LoopSectionNaming.FormatGroupedSectionName("Group 5", 3));
        Assert.Equal("Verse 1.2", LoopSectionNaming.FormatGroupedSectionName("Verse 1", 2));
        Assert.Equal("#2", LoopSectionNaming.FormatGroupedSectionName("   ", 2));
    }

    [Fact]
    public void GetGroupPrefixShortensLongGroupNamesAtWordBoundary()
    {
        Assert.Equal("Intro", LoopSectionNaming.GetGroupPrefix("Intro"));
        Assert.Equal("Guitar Solo", LoopSectionNaming.GetGroupPrefix("Guitar Solo"));
        Assert.Equal("Acoustic Guitar", LoopSectionNaming.GetGroupPrefix("Acoustic Guitar Solo"));
        Assert.Equal("Acoustic Guitar 1", LoopSectionNaming.FormatGroupedSectionName("Acoustic Guitar Solo", 1));
        Assert.Equal("Acoustic Solo", LoopSectionNaming.GetGroupPrefix("Acoustic Solo - Breakdown Section"));
        Assert.Equal("VeryLongSingleWo", LoopSectionNaming.GetGroupPrefix("VeryLongSingleWordGroupName"));
    }

    [Fact]
    public void RefreshAutoNamesUpdatesAutoNamedItemsAndPreservesCustomNames()
    {
        var introCustom = new LoopSection { Name = "Main Riff", IsAutoNamed = false };
        var introAuto1 = new LoopSection { Name = "old", IsAutoNamed = true };
        var introAuto3 = new LoopSection { Name = "old", IsAutoNamed = true };
        var introGroup = new LoopSectionGroup
        {
            Name = "Intro",
            IsAutoNamed = false,
            Sections = [introAuto1, introCustom, introAuto3]
        };

        var autoGroupChild1 = new LoopSection { Name = "old", IsAutoNamed = true };
        var autoGroupChild2 = new LoopSection { Name = "old", IsAutoNamed = true };
        var autoGroup = new LoopSectionGroup
        {
            Name = "Group 99",
            IsAutoNamed = true,
            Sections = [autoGroupChild1, autoGroupChild2]
        };

        var loose1 = new LoopSection { Name = "old", IsAutoNamed = true };
        var looseCustom = new LoopSection { Name = "Outro Lick", IsAutoNamed = false };
        var loose3 = new LoopSection { Name = "old", IsAutoNamed = true };

        ILoopItem[] items = [introGroup, autoGroup, loose1, looseCustom, loose3];
        LoopSectionNaming.RefreshAutoNames(items);

        Assert.Equal("Intro", introGroup.Name);
        Assert.Equal("Intro 1", introAuto1.Name);
        Assert.Equal("Main Riff", introCustom.Name);
        Assert.Equal("Intro 3", introAuto3.Name);

        Assert.Equal("Group 2", autoGroup.Name);
        Assert.Equal("Group 2.1", autoGroupChild1.Name);
        Assert.Equal("Group 2.2", autoGroupChild2.Name);

        Assert.Equal("#1", loose1.Name);
        Assert.Equal("Outro Lick", looseCustom.Name);
        Assert.Equal("#3", loose3.Name);

        // Renaming the auto-named group to a custom name updates its auto-named children.
        autoGroup.IsAutoNamed = false;
        autoGroup.Name = "pt 2";
        LoopSectionNaming.RefreshAutoNames(items);

        Assert.Equal("pt 2.1", autoGroupChild1.Name);
        Assert.Equal("pt 2.2", autoGroupChild2.Name);
    }

    [Fact]
    public void AdoptLegacyAutoNameOnlyAdoptsDefaultSectionNames()
    {
        var legacy = new LoopSection { Name = "Section 28", IsAutoNamed = false };
        var custom = new LoopSection { Name = "Solo Lick", IsAutoNamed = false };

        LoopSectionNaming.AdoptLegacyAutoNameIfApplicable(legacy);
        LoopSectionNaming.AdoptLegacyAutoNameIfApplicable(custom);

        Assert.True(legacy.IsAutoNamed);
        Assert.False(custom.IsAutoNamed);
    }

    [Fact]
    public void FormatTimelinePreviewLabelAvoidsRedundantGroupPrefix()
    {
        var intro = new LoopSectionGroup { Name = "Intro" };
        var autoChild = new LoopSection { Name = "Intro 1", Group = intro };
        var customChild = new LoopSection { Name = "Main Riff", Group = intro };

        var pt2 = new LoopSectionGroup { Name = "pt 2" };
        var pt2Child = new LoopSection { Name = "pt 2.1", Group = pt2 };

        var longGroup = new LoopSectionGroup { Name = "Acoustic Guitar Solo" };
        var longChild = new LoopSection { Name = "Acoustic Guitar 2", Group = longGroup };

        Assert.Equal("Intro 1", LoopSectionNaming.FormatTimelinePreviewLabel(autoChild));
        Assert.Equal("Intro › Main Riff", LoopSectionNaming.FormatTimelinePreviewLabel(customChild));
        Assert.Equal("pt 2.1", LoopSectionNaming.FormatTimelinePreviewLabel(pt2Child));
        Assert.Equal("Acoustic Guitar 2", LoopSectionNaming.FormatTimelinePreviewLabel(longChild));
    }

    [Fact]
    public void GenerateSectionsCreatesAutoNamedCompactSections()
    {
        var sections = LoopSectionEditEngine.GenerateSections(
            TimeSpan.Zero,
            TimeSpan.FromSeconds(24),
            TimeSpan.FromSeconds(8),
            LoopSection.MinDuration);

        Assert.Equal(3, sections.Count);
        Assert.All(sections, s => Assert.True(s.IsAutoNamed));
        Assert.Equal(["#1", "#2", "#3"], sections.Select(s => s.Name).ToArray());
    }
}
