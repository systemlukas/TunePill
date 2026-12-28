using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace TunePill;

/// <summary>Lists every app that makes sound, each with a switch for showing it in the pill.</summary>
sealed class AppPicker : Window
{
    readonly MediaService _media;
    readonly Settings _settings;
    readonly Action _changed;
    readonly StackPanel _list = new();
    readonly TextBlock _empty = Label("Nothing is making sound yet. Play something and it appears here.", 13, 0x99);
    readonly Dictionary<string, Row> _rows = new();
    bool _busy, _filling;

    static readonly ResourceDictionary Look = (ResourceDictionary)XamlReader.Parse("""
        <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Style x:Key="Switch" TargetType="CheckBox">
            <Setter Property="Foreground" Value="White"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="HorizontalContentAlignment" Value="Stretch"/>
            <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
            <Setter Property="Template"><Setter.Value>
              <ControlTemplate TargetType="CheckBox">
                <Border x:Name="Back" CornerRadius="10" Padding="10,9" Background="#00FFFFFF" BorderThickness="1" BorderBrush="Transparent">
                  <Grid>
                    <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                    <ContentPresenter VerticalAlignment="Center"/>
                    <Border x:Name="Track" Grid.Column="1" Width="40" Height="22" CornerRadius="11" Margin="14,0,0,0" Background="#33FFFFFF" VerticalAlignment="Center">
                      <Ellipse x:Name="Knob" Width="16" Height="16" Margin="3,0" HorizontalAlignment="Left" Fill="White"/>
                    </Border>
                  </Grid>
                </Border>
                <ControlTemplate.Triggers>
                  <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Back" Property="Background" Value="#12FFFFFF"/></Trigger>
                  <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Back" Property="BorderBrush" Value="#99FFFFFF"/></Trigger>
                  <Trigger Property="IsChecked" Value="True">
                    <Setter TargetName="Track" Property="Background" Value="#78DCFF"/>
                    <Setter TargetName="Knob" Property="HorizontalAlignment" Value="Right"/>
                    <Setter TargetName="Knob" Property="Fill" Value="#0B1A20"/>
                  </Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate>
            </Setter.Value></Setter>
          </Style>
          <Style TargetType="ScrollBar">
            <Setter Property="Width" Value="8"/><Setter Property="MinWidth" Value="8"/>
            <Setter Property="Template"><Setter.Value>
              <ControlTemplate TargetType="ScrollBar">
                <Track x:Name="PART_Track" IsDirectionReversed="True"><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType="Thumb">
                  <Border Background="#44FFFFFF" CornerRadius="3" Margin="1,2"/>
                </ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track>
              </ControlTemplate>
            </Setter.Value></Setter>
          </Style>
        </ResourceDictionary>
        """);

    sealed class Row
    {
        public required CheckBox Switch;
        public required TextBlock Status;
        public required string Name;
    }

    public AppPicker(MediaService media, Settings settings, Action changed)
    {
        (_media, _settings, _changed) = (media, settings, changed);
        Title = "TunePill apps";
        Resources = Look;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        Background = new SolidColorBrush(Color.FromRgb(0x16, 0x17, 0x1A));
        Width = 420;
        SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var header = new StackPanel { Margin = new Thickness(26, 22, 26, 12) };
        var title = Label("Apps in the pill", 20, 0xFF);
        title.FontWeight = FontWeights.SemiBold;
        header.Children.Add(title);
        header.Children.Add(Label("Every app that makes sound is listed here. Switch on the ones you want to see.", 13, 0x99));
        _empty.Margin = new Thickness(10, 14, 10, 14);
        _list.Children.Add(_empty);
        var scroll = new ScrollViewer { Content = _list, MaxHeight = 400, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(16, 0, 16, 0), Focusable = false };

        var news = MakeSwitch("Show new players automatically", "Music and video apps you have not set yet", null, out _);
        news.IsChecked = settings.ShowNewPlayers;
        OnToggle(news, async on => { settings.ShowNewPlayers = on; Apply(); await RefreshAsync(); });
        var footer = new Border { Child = news, BorderBrush = new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255)), BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(16, 10, 16, 14), Padding = new Thickness(0, 8, 0, 0) };

        var page = new StackPanel();
        foreach (UIElement e in new UIElement[] { header, scroll, footer }) page.Children.Add(e);
        Content = page;

        SourceInitialized += (_, _) => Native.DarkTitleBar(new WindowInteropHelper(this).Handle);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += async (_, _) => await RefreshAsync();
        Loaded += async (_, _) => { timer.Start(); await RefreshAsync(); };
        Closed += (_, _) => timer.Stop();
    }

    static TextBlock Label(string text, double size, byte strength) => new()
    {
        Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromArgb(strength, 255, 255, 255))
    };

    static CheckBox MakeSwitch(string name, string status, string? iconOf, out TextBlock statusText)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = Label(name, 14, 0xFF);
        (title.TextWrapping, title.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        text.Children.Add(title);
        text.Children.Add(statusText = Label(status, 12, 0x99));
        var content = new DockPanel();
        if (iconOf is not null)
        {
            var image = new Image { Source = Native.AppIcon(iconOf), Width = 32, Height = 32, Margin = new Thickness(0, 0, 12, 0) };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            content.Children.Add(image);
        }
        content.Children.Add(text);
        var box = new CheckBox { Content = content, Style = (Style)Look["Switch"] };
        AutomationProperties.SetName(box, name);
        return box;
    }

    /// <summary>Checked and Unchecked, unlike Click, also fire when a screen reader flips the switch.</summary>
    void OnToggle(CheckBox box, Action<bool> set)
    {
        box.Checked += (_, _) => { if (!_filling) set(true); };
        box.Unchecked += (_, _) => { if (!_filling) set(false); };
    }

    void Apply() { _settings.Save(); _changed(); }

    public async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            foreach (var app in await _media.AppsAsync())
            {
                if (!_rows.TryGetValue(app.Key, out var row)) row = Add(app);
                _filling = true;
                row.Switch.IsChecked = _settings.Shows(app.Key, app.HasMedia);
                _filling = false;
                row.Status.Text = (app.Playing ? "Playing now" : app.Open ? "Open" : "Not running")
                    + (app.Open && !app.HasMedia ? " · no song info right now" : "");
            }
            _empty.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { _busy = false; }
    }

    Row Add(ListedApp app)
    {
        var box = MakeSwitch(app.Name, "", app.Location, out var status);
        var row = new Row { Switch = box, Status = status, Name = app.Name };
        OnToggle(box, on => { _settings.Apps[app.Key] = new AppChoice(app.Name, app.Location, on); Apply(); });
        // Alphabetical, so rows never jump around while sounds start and stop.
        int at = _rows.Values.Count(r => StringComparer.CurrentCultureIgnoreCase.Compare(r.Name, app.Name) <= 0);
        _rows[app.Key] = row;
        _list.Children.Insert(at, box);
        return row;
    }
}
