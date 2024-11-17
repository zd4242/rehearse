using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using System.Collections;

namespace SongLibrary.Views.Components;

public partial class ResponsiveGridPanel : UserControl
{
    private UniformGrid? _uniformGrid;
    private ItemsControl? _itemsControl;

    public static readonly StyledProperty<IEnumerable> ItemsSourceProperty =
        AvaloniaProperty.Register<ResponsiveGridPanel, IEnumerable>(
            nameof(ItemsSource));

    public static readonly StyledProperty<IDataTemplate> ItemTemplateProperty =
        AvaloniaProperty.Register<ResponsiveGridPanel, IDataTemplate>(
            nameof(ItemTemplate));

    public IEnumerable ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public IDataTemplate ItemTemplate
    {
        get => GetValue(ItemTemplateProperty);
        set => SetValue(ItemTemplateProperty, value);
    }

    public ResponsiveGridPanel()
    {
        InitializeComponent();

        _itemsControl = this.FindControl<ItemsControl>("PART_ItemsControl");
        _uniformGrid = this.FindControl<UniformGrid>("PART_UniformGrid");

        if (_itemsControl != null)
        {
            _itemsControl.PropertyChanged += ItemsControl_PropertyChanged;
        }

        this.GetObservable(BoundsProperty).Subscribe(_ => UpdateLayout());
    }

    private void ItemsControl_PropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property.Name == nameof(ItemsControl.ItemsSource))
        {
            _itemsControl!.ItemsSource = ItemsSource;
        }
        else if (e.Property.Name == nameof(ItemsControl.ItemTemplate))
        {
            _itemsControl!.ItemTemplate = ItemTemplate;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ItemsSourceProperty && _itemsControl != null)
        {
            _itemsControl.ItemsSource = ItemsSource;
        }
        else if (change.Property == ItemTemplateProperty && _itemsControl != null)
        {
            _itemsControl.ItemTemplate = ItemTemplate;
        }
    }

    private void UpdateLayout()
    {
        if (_uniformGrid == null || Bounds.Width <= 0) return;

        // Calculate number of columns based on window width
        // Minimum card width of 250, maximum of 400
        int columns = Math.Max(1, (int)(Bounds.Width / 300));
        _uniformGrid.Columns = columns;
    }
}