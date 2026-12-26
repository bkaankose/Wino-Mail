using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Linux.Views.Common;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Onboarding;

/// <summary>Connection state next to a server section (Windows ConnectionStatusPill).</summary>
internal sealed class ConnectionStatusView
{
    private readonly StatusLabel _status = new();

    public ConnectionStatusView() => Apply(ConnectionTestState.NotTested);

    public Gtk.Widget Root => _status.Root;

    public void Apply(ConnectionTestState state)
    {
        var (text, tone) = state switch
        {
            ConnectionTestState.Testing => (Translator.ImapSetup_StatusTesting, StatusTone.Neutral),
            ConnectionTestState.Succeeded => (Translator.ImapSetup_StatusConnected, StatusTone.Success),
            ConnectionTestState.Failed => (Translator.ImapSetup_StatusFailed, StatusTone.Critical),
            _ => (Translator.ImapSetup_StatusNotTested, StatusTone.Neutral),
        };
        _status.Apply(text, tone, state == ConnectionTestState.Testing);
    }
}

/// <summary>
/// The add-account steps on the server page: Features, Sign in and Servers (Windows). Features is done when the apps were
/// chosen on the setup page before. The current step has an accent number, a finished one a check mark.
/// </summary>
internal sealed class SetupStepIndicator
{
    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
    private readonly Step _features;
    private readonly Step _signIn;
    private readonly Step _servers;

    public SetupStepIndicator()
    {
        _root.SetHalign(Gtk.Align.Center);
        _features = new Step("1", Translator.ImapSetup_StepFeatures);
        _signIn = new Step("2", Translator.ImapSetup_StepSignIn);
        _servers = new Step("3", Translator.ImapSetup_StepServers);
        _root.Append(_features.Root);
        _root.Append(Connector());
        _root.Append(_signIn.Root);
        _root.Append(Connector());
        _root.Append(_servers.Root);
        SetCurrent(ImapSetupStep.SignIn);
    }

    public Gtk.Widget Root => _root;

    public void SetCurrent(ImapSetupStep step)
    {
        _features.Apply(done: step != ImapSetupStep.Features, current: step == ImapSetupStep.Features);
        _signIn.Apply(done: step == ImapSetupStep.Servers, current: step == ImapSetupStep.SignIn);
        _servers.Apply(done: false, current: step == ImapSetupStep.Servers);
    }

    private static Gtk.Widget Connector()
    {
        var line = Gtk.Separator.New(Gtk.Orientation.Horizontal);
        line.SetSizeRequest(24, -1);
        line.SetValign(Gtk.Align.Center);
        return line;
    }

    private sealed class Step
    {
        private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        private readonly Gtk.Label _circle;
        private readonly string _number;
        private readonly Gtk.Label _title;

        public Step(string number, string title)
        {
            _number = number;
            _circle = Gtk.Label.New(number);
            _circle.AddCssClass("wino-setup-step-number");
            _circle.SetSizeRequest(22, 22);
            _title = Gtk.Label.New(title);
            _root.Append(_circle);
            _root.Append(_title);
            WinoA11y.Label(_root, title);
        }

        public Gtk.Widget Root => _root;

        public void Apply(bool done, bool current)
        {
            _circle.SetText(done ? "✓" : _number);
            if (done || current) _circle.AddCssClass("wino-setup-step-accent");
            else _circle.RemoveCssClass("wino-setup-step-accent");
            if (current)
            {
                _title.AddCssClass("heading");
                _title.RemoveCssClass("dim-label");
            }
            else
            {
                _title.RemoveCssClass("heading");
                _title.AddCssClass("dim-label");
            }
        }
    }
}
