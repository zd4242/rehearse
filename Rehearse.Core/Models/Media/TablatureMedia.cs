using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using ReactiveUI.Fody.Helpers;

namespace Rehearse.Models.Media;

public class TablatureMedia : MediaBase
{
    [Reactive] public ObservableCollection<Guid> ImageIds { get; set; } = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TablatureExtractionMetadata? ExtractionMetadata { get; set; }

    public TablatureMedia()
    {
        Title = "Tablature";
    }
}