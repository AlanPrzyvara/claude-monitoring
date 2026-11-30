using ClaudeMonitoring.App.Controls;
using ClaudeMonitoring.Core.Accounts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace ClaudeMonitoring.App.Views;

/// <summary>"Aparência" section of the settings window. Every change applies live to the floating window.</summary>
public sealed partial class AppearancePage : UserControl
{
    private static readonly (string Hex, string Name)[] TintPresets =
    [
        ("#15151A", "Grafite"), ("#000000", "Preto"), ("#0F1424", "Azul-noite"), ("#1C1512", "Café"),
        ("#101A15", "Musgo"), ("#1A1220", "Ameixa"), ("#2A2A31", "Cinza"),
    ];

    private static readonly (string Hex, string Name)[] AccentPresets =
    [
        ("#D97757", "Terracota (padrão)"), ("#E0A040", "Âmbar"), ("#F07067", "Coral"), ("#E86FA8", "Rosa"),
        ("#9C7CF4", "Violeta"), ("#5B9CF5", "Azul"), ("#3FBFA8", "Verde-água"), ("#6CC070", "Verde"),
    ];

    private static readonly string[] ModeLabels = ["Acrílico", "Transparente", "Mica", "Sólido"];

    private static readonly string[] ModeHelp =
    [
        "Acrílico (desfoque): o que está atrás da janela aparece desfocado e escurecido pela cor do fundo.",
        "Transparente: sem desfoque — dá para ver o que está atrás; a opacidade define quanto da cor cobre.",
        "Mica: tingido pelo papel de parede, discreto como as janelas do Windows 11.",
        "Sólido: fundo opaco na cor escolhida.",
    ];

    private readonly App _app;
    private readonly List<ToggleButton> _modes;
    private readonly TextBlock _modeHelp = AccountsWindow.Note("");
    private readonly Slider _background = NewSlider(0, 100);
    private readonly Slider _cards = NewSlider(0, 100);
    private readonly Slider _content = NewSlider((int)(AppearanceSettings.MinContentOpacity * 100), 100);
    private readonly Slider _zoom = NewSlider((int)(AppSettings.MinZoom * 100), (int)(AppSettings.MaxZoom * 100));
    private readonly TextBlock _zoomValue = ValueText();
    private readonly TextBlock _backgroundValue = ValueText();
    private readonly TextBlock _cardsValue = ValueText();
    private readonly TextBlock _contentValue = ValueText();
    private readonly ToggleSwitch _effects = new() { OnContent = "Ligado", OffContent = "Desligado", MinWidth = 0 };
    private readonly Border _readability;
    private readonly ColorChoice _tint;
    private readonly ColorChoice _accent;
    private bool _loading;

    private AppearanceSettings A => _app.Settings.Appearance;

    public AppearancePage(App app)
    {
        _app = app;
        var root = new StackPanel { Spacing = 12 };
        root.Children.Add(AccountsWindow.Note("Ajuste o visual da janela flutuante. As mudanças aparecem na hora."));

        // ---- size ----
        root.Children.Add(AccountsWindow.Header("Tamanho"));
        var sz = new StackPanel { Spacing = 10 };
        sz.Children.Add(SliderRow("Tamanho da janela", _zoom, _zoomValue));
        sz.Children.Add(AccountsWindow.Note("Dica: Ctrl + roda do mouse sobre a janela também ajusta o tamanho. " +
                                            "Para ocupar ainda menos espaço, use o botão de modo compacto no topo da janela, " +
                                            "que deixa só os anéis — e o de minimizar, que esconde a janela na bandeja."));
        root.Children.Add(Theme.Card(sz, new Thickness(16, 14, 16, 16)));

        // ---- background ----
        root.Children.Add(AccountsWindow.Header("Fundo"));
        var bg = new StackPanel { Spacing = 12 };
        var (track, items) = Theme.Segmented(ModeLabels, 0, i =>
        {
            if (_loading) return;
            A.Backdrop = AppearanceSettings.Backdrops[i];
            Changed();
        });
        _modes = items;
        bg.Children.Add(track);
        bg.Children.Add(_modeHelp);
        bg.Children.Add(SliderRow("Opacidade do fundo", _background, _backgroundValue));
        _tint = new ColorChoice(TintPresets, () => A.TintColor, hex =>
        {
            A.TintColor = hex;
            Changed();
        }, live: true);
        bg.Children.Add(LabeledRow("Cor do fundo", _tint));
        root.Children.Add(Theme.Card(bg, new Thickness(16, 14, 16, 16)));

        // ---- cards / content ----
        root.Children.Add(AccountsWindow.Header("Cartões e conteúdo"));
        var cc = new StackPanel { Spacing = 12 };
        cc.Children.Add(SliderRow("Opacidade dos cartões", _cards, _cardsValue));
        cc.Children.Add(SliderRow("Opacidade geral do conteúdo", _content, _contentValue));
        var warnText = AccountsWindow.Note("Com fundo e cartões muito transparentes o texto pode ficar difícil de ler sobre janelas claras. " +
                                           "Aumente a opacidade dos cartões ou do fundo se precisar.");
        warnText.Foreground = Theme.Warning;
        _readability = new Border { Background = Theme.WarningSoft, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 12, 9), Child = warnText };
        cc.Children.Add(_readability);
        root.Children.Add(Theme.Card(cc, new Thickness(16, 14, 16, 16)));

        // ---- accent ----
        root.Children.Add(AccountsWindow.Header("Destaque"));
        var ac = new StackPanel { Spacing = 12 };
        var effectsRow = new Grid { ColumnSpacing = 12 };
        effectsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        effectsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var effectsText = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        effectsText.Children.Add(Theme.Text("Efeitos de destaque (brilho laranja)", "BodyStrongTextStyle"));
        effectsText.Children.Add(Theme.Text("Brilho suave no topo da janela e no cartão da conta recomendada.", "CaptionTextStyle"));
        effectsRow.Children.Add(effectsText);
        Grid.SetColumn(_effects, 1);
        effectsRow.Children.Add(_effects);
        ac.Children.Add(effectsRow);
        _accent = new ColorChoice(AccentPresets, () => A.AccentColor, hex =>
        {
            A.AccentColor = hex;
            Changed();
        }, live: true);
        ac.Children.Add(LabeledRow("Cor de destaque", _accent));
        root.Children.Add(Theme.Card(ac, new Thickness(16, 14, 16, 16)));

        var reset = new Button { Content = "Restaurar padrão", Style = Theme.Style("SecondaryButtonStyle"), HorizontalAlignment = HorizontalAlignment.Left };
        reset.Click += (_, _) =>
        {
            A.ResetToDefaults();
            _app.Settings.Zoom = 1.0;
            Load();
            Changed();
        };
        root.Children.Add(reset);

        _zoom.StepFrequency = 5;
        _zoom.SmallChange = 5;
        _zoom.ValueChanged += (_, e) => SliderChanged(() => _app.Settings.Zoom = Math.Clamp(e.NewValue / 100, AppSettings.MinZoom, AppSettings.MaxZoom));
        _background.ValueChanged += (_, e) => SliderChanged(() => A.BackgroundOpacity = e.NewValue / 100);
        _cards.ValueChanged += (_, e) => SliderChanged(() => A.CardOpacity = e.NewValue / 100);
        _content.ValueChanged += (_, e) => SliderChanged(() => A.ContentOpacity = e.NewValue / 100);
        _effects.Toggled += (_, _) =>
        {
            if (_loading) return;
            A.AccentEffects = _effects.IsOn;
            Changed();
        };

        Content = root;
        Load();
    }

    private static Slider NewSlider(int min, int max) => new()
    {
        Minimum = min,
        Maximum = max,
        StepFrequency = 1,
        SmallChange = 1,
        LargeChange = 10,
        IsThumbToolTipEnabled = false,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static TextBlock ValueText()
    {
        var t = Theme.Text("", "BodyStrongTextStyle");
        t.VerticalAlignment = VerticalAlignment.Center;
        t.HorizontalAlignment = HorizontalAlignment.Right;
        return t;
    }

    private static Grid SliderRow(string label, Slider slider, TextBlock value)
    {
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        var l = Theme.Text(label);
        l.FontSize = 13;
        l.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(l);
        Grid.SetColumn(slider, 1);
        g.Children.Add(slider);
        Grid.SetColumn(value, 2);
        g.Children.Add(value);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(slider, label);
        return g;
    }

    private static Grid LabeledRow(string label, UIElement content)
    {
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var l = Theme.Text(label);
        l.FontSize = 13;
        l.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(l);
        Grid.SetColumn((FrameworkElement)content, 1);
        g.Children.Add(content);
        return g;
    }

    private void SliderChanged(Action set)
    {
        UpdateLabels();
        if (_loading) return;
        set();
        Changed();
    }

    private void Changed()
    {
        _app.AppearanceChanged();
        UpdateLabels();
    }

    private void Load()
    {
        _loading = true;
        try
        {
            var a = A;
            _zoom.Value = Math.Round(_app.Settings.Zoom * 100);
            Theme.Select(_modes, Math.Max(0, Array.IndexOf(AppearanceSettings.Backdrops, a.Backdrop)));
            _background.Value = Math.Round(a.BackgroundOpacity * 100);
            _cards.Value = Math.Round(a.CardOpacity * 100);
            _content.Value = Math.Round(a.ContentOpacity * 100);
            _effects.IsOn = a.AccentEffects;
            _tint.Refresh();
            _accent.Refresh();
        }
        finally
        {
            _loading = false;
        }
        UpdateLabels();
    }

    private void UpdateLabels()
    {
        var a = A;
        _zoomValue.Text = $"{_zoom.Value:0}%";
        _backgroundValue.Text = $"{_background.Value:0}%";
        _cardsValue.Text = $"{_cards.Value:0}%";
        _contentValue.Text = $"{_content.Value:0}%";
        var modeIndex = Math.Max(0, Array.IndexOf(AppearanceSettings.Backdrops, a.Backdrop));
        _modeHelp.Text = ModeHelp[modeIndex];
        var solid = a.Backdrop == AppearanceSettings.Solid;
        _background.IsEnabled = !solid;
        _backgroundValue.Opacity = solid ? 0.4 : 1;
        _readability.Visibility = !solid && a.BackgroundOpacity < 0.3 && a.CardOpacity < 0.35
            ? Visibility.Visible
            : Visibility.Collapsed;
    }
}
