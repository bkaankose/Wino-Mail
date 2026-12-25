using Android.Content;
using Android.Views;
using Android.Widget;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.ViewModels.Calendar;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Calendar;

/// <summary>The scheduling assistant (#1349): the "Find a time" row with who is busy at the chosen time, and its section.</summary>
public sealed partial class CalendarEventComposeFragment
{
    private SchedulingAssistantSection? _scheduling;

    private void BuildScheduling(Context context, CalendarEventComposePageViewModel viewModel, IDispatcher dispatcher)
    {
        var assistant = viewModel.Scheduling;
        var toggle = new CalendarFormRow(context, WinoIconGlyph.People, compact: true) { ShowsGlyph = false };
        toggle.SetTextColor(WinoColors.AccentText(context));
        toggle.OnTap(() => assistant.ToggleCommand.Execute(null));
        _column!.AddView(toggle);

        _scheduling = new SchedulingAssistantSection(context, assistant, Bindings, dispatcher, ReportError) { Visibility = ViewStates.Gone };
        int inset = WinoTokens.Px(context, Resource.Dimension.wino_space_l);
        _column.AddView(_scheduling, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            MarginStart = inset,
            MarginEnd = inset,
            BottomMargin = WinoTokens.Px(context, Resource.Dimension.wino_space_s)
        });

        BindScheduling(assistant, dispatcher, nameof(assistant.ToggleText), vm => vm.ToggleText, text => { toggle.Text = text; toggle.ContentDescription = text; });
        BindScheduling(assistant, dispatcher, nameof(assistant.StatusText), vm => vm.StatusText, text => toggle.Supporting = text);
        BindScheduling(assistant, dispatcher, nameof(assistant.HasConflict), vm => vm.HasConflict,
            conflict => toggle.SetSupportingColor(conflict ? WinoColors.Critical(context) : WinoColors.SecondaryText(context)));
        BindScheduling(assistant, dispatcher, nameof(assistant.IsOpen), vm => vm.IsOpen, open => _scheduling.Visibility = open ? ViewStates.Visible : ViewStates.Gone);
        viewModel.ActivateScheduling();
    }

    private void BindScheduling<TValue>(SchedulingAssistantViewModel assistant, IDispatcher dispatcher, string property, Func<SchedulingAssistantViewModel, TValue> read, Action<TValue> apply)
        => Bindings.Own(new Wino.Presentation.Bindings.PropertyBinding<SchedulingAssistantViewModel, TValue>(assistant, property, read, apply, dispatcher, ReportError));
}
