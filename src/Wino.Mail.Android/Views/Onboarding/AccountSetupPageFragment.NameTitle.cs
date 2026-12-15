using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using Google.Android.Material.Color;
using Wino.Core.Domain;
using Wino.Mail.ViewModels;
using Wino.Presentation.Android;
using Wino.Presentation.Android.Bindings;

namespace Wino.Mail.Android.Views.Onboarding;

/// <summary>
/// The review step's headline (Windows AccountNameTitle): the account name as a large centred field with the colour
/// button beside it and one caption line. The primary and sign-in buttons stay enabled; pressing one without a usable
/// name shakes the field and keeps it red until the name changes.
/// </summary>
public sealed partial class AccountSetupPageFragment
{
    private static readonly float[] AccountNameShakeOffsetsDp = [0, -12, 12, -9, 9, -5, 5, 0];

    private void BindAccountNameTitle(View view, Context context, ViewBinder binder, AccountSetupPageViewModel viewModel)
    {
        if (view.FindViewById<LinearLayout>(Resource.Id.setup_page_name_title) is not { } block) return;
        int Dp(double value) => WinoUnits.Dp(context, value);

        var column = new WinoMaxWidthLayout(context) { MaxWidthDp = 516 };
        block.AddView(column, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            Gravity = GravityFlags.CenterHorizontal
        });

        // Equal slots on both sides keep the field centred with the colour button at its end.
        var row = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        column.AddView(row, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        row.AddView(new Space(context), new LinearLayout.LayoutParams(Dp(48), Dp(48)));

        var field = new AndroidX.AppCompat.Widget.AppCompatEditText(context)
        {
            Id = View.GenerateViewId(),
            Gravity = GravityFlags.Center,
            Hint = Translator.AccountSetup_Review_NamePlaceholder,
            InputType = InputTypes.ClassText | InputTypes.TextFlagCapWords
        };
        field.SetSingleLine(true);
        field.SetTextSize(ComplexUnitType.Sp, 28);
        field.Typeface = Typeface.Create("sans-serif-medium", TypefaceStyle.Normal);
        field.SetTextColor(WinoColors.PrimaryText(context));
        row.AddView(field, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));

        row.AddView(AccountColorButton(context, binder, viewModel), new LinearLayout.LayoutParams(Dp(48), Dp(48)));

        var caption = new TextView(context) { Gravity = GravityFlags.CenterHorizontal, LabelFor = field.Id };
        caption.SetTextAppearance(Resource.Style.TextAppearance_Wino_Caption);
        caption.AccessibilityLiveRegion = AccessibilityLiveRegion.Assertive;
        block.AddView(caption, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = Dp(4)
        });

        binder.TwoWayText(field, viewModel, nameof(viewModel.AccountName), vm => vm.AccountName, (vm, value) => vm.AccountName = value);
        SubmitOnEnter(field, binder, viewModel);

        var error = new global::Android.Graphics.Color(MaterialColors.GetColor(context, Resource.Attribute.colorError, WinoColors.Critical(context).ToArgb()));

        // Dashed while idle, a solid accent line while typing, solid red while the name is refused.
        void Render()
        {
            var hasError = viewModel.HasAccountNameError;
            var color = hasError ? error : field.HasFocus ? WinoColors.Accent(context) : WinoColors.TertiaryText(context);
            var thickness = Dp(2);
            var line = new GradientDrawable();
            line.SetColor(global::Android.Graphics.Color.Transparent);
            if (hasError || field.HasFocus) line.SetStroke(thickness, color);
            else line.SetStroke(thickness, color, Dp(4), Dp(4));
            field.Background = new InsetDrawable(line, -2 * thickness, -2 * thickness, -2 * thickness, 0);
            field.SetPadding(Dp(4), Dp(2), Dp(4), Dp(8));
            field.SetHintTextColor(hasError ? error : WinoColors.TertiaryText(context));
        }

        EventHandler<View.FocusChangeEventArgs> focusChanged = (_, _) => Render();
        field.FocusChange += focusChanged;
        binder.Scope.Own(new ActionDisposable(() => field.FocusChange -= focusChanged));

        binder.BindAny(viewModel, vm => vm.HasAccountNameError ? vm.AccountNameError : null, text =>
        {
            caption.Text = text ?? Translator.AccountSetup_Review_NameDescription;
            caption.SetTextColor(text is null ? WinoColors.SecondaryText(context) : error);
            Render();
        });
        binder.BindAny(viewModel, vm => vm.IsAccountNameTitle, visible => OnboardingViews.Show(block, visible));

        // On the review step the step's question is the heading of the app rows, under the name.
        if (view.FindViewById<TextView>(Resource.Id.setup_page_title) is { } title)
            binder.BindAny(viewModel, vm => vm.IsAccountNameTitle, isNameTitle =>
            {
                title.SetTextSize(ComplexUnitType.Sp, isNameTitle ? 20 : 28);
                title.Typeface = Typeface.Create(isNameTitle ? "sans-serif-medium" : "sans-serif", TypefaceStyle.Normal);
                if (title.LayoutParameters is ViewGroup.MarginLayoutParams margins)
                {
                    margins.TopMargin = isNameTitle ? Dp(8) : 0;
                    title.LayoutParameters = margins;
                }
            });

        EventHandler attention = (_, _) => block.Post(() =>
        {
            Render();
            if (field.RequestFocus())
                (context.GetSystemService(Context.InputMethodService) as InputMethodManager)?.ShowSoftInput(field, ShowFlags.Implicit);
            if (!AreAnimationsEnabled(context)) return;
            var animator = ObjectAnimator.OfFloat(row, "translationX", AccountNameShakeOffsetsDp.Select(dp => (float)Dp(dp)).ToArray());
            if (animator is null) return;
            animator.SetDuration(420);
            animator.Start();
        });
        viewModel.AccountNameAttentionRequested += attention;
        binder.Scope.Own(new ActionDisposable(() => viewModel.AccountNameAttentionRequested -= attention));
    }

    /// <summary>False when the user turned animations off (Remove animations, or the animator scale at zero).</summary>
    private static bool AreAnimationsEnabled(Context context)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(26)) return ValueAnimator.AreAnimatorsEnabled();
        return global::Android.Provider.Settings.Global.GetFloat(context.ContentResolver, global::Android.Provider.Settings.Global.AnimatorDurationScale, 1f) != 0f;
    }
}
