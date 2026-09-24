using Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

namespace Rehearse.Tests;

public class TablaturePageOrderTests
{
    private static readonly Guid _a = Guid.NewGuid();
    private static readonly Guid _b = Guid.NewGuid();
    private static readonly Guid _c = Guid.NewGuid();
    private static readonly Guid _missing = Guid.NewGuid();

    [Fact]
    public void MovingToFrontKeepsUndisplayedPageBesideItsNeighbours()
    {
        // Displayed: A, B, C (the missing page isn't shown). C is dragged to the front.
        List<Guid> stored = [_a, _missing, _b, _c];

        TablaturePageOrder.MoveBesideDisplayedNeighbour(stored, _c, displayedNextId: _a, displayedPreviousId: null);

        Assert.Equal([_c, _a, _missing, _b], stored);
    }

    [Fact]
    public void MovingToEndPlacesPageAfterLastDisplayedPage()
    {
        // Displayed: A, B, C. A is dragged to the end.
        List<Guid> stored = [_a, _missing, _b, _c];

        TablaturePageOrder.MoveBesideDisplayedNeighbour(stored, _a, displayedNextId: null, displayedPreviousId: _c);

        Assert.Equal([_missing, _b, _c, _a], stored);
    }

    [Fact]
    public void SwappingAdjacentPagesAroundUndisplayedPage()
    {
        // Displayed: A, B. B moves up past A, with the missing page stored between them.
        List<Guid> stored = [_a, _missing, _b];

        TablaturePageOrder.MoveBesideDisplayedNeighbour(stored, _b, displayedNextId: _a, displayedPreviousId: null);

        Assert.Equal([_b, _a, _missing], stored);
    }
}
