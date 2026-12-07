using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Widget;
using DialogFragment = AndroidX.Fragment.App.DialogFragment;
using Fragment = AndroidX.Fragment.App.Fragment;
using FragmentManager = AndroidX.Fragment.App.FragmentManager;
using AndroidX.RecyclerView.Widget;
using Google.Android.Material.BottomSheet;
using Google.Android.Material.Button;
using Google.Android.Material.ProgressIndicator;
using Google.Android.Material.Tabs;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Android.Views.Contacts;
using Wino.Mail.Android.Views.Mail;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Android;
using Wino.Presentation.Android.Bindings;
using Wino.Presentation.Bindings;
using PopupMenu = AndroidX.AppCompat.Widget.PopupMenu;
using TooltipCompat = AndroidX.AppCompat.Widget.TooltipCompat;

namespace Wino.Mail.Android.Views.PersonHub;

/// <summary>
/// The person hub (Windows PersonHubPanel; Mac and iOS person hub popovers) as a modal bottom sheet over the shared
/// <see cref="PersonHubViewModel"/>: the header, then Overview (contact lines with Copy, Send mail, Open in People or Add
/// to contacts, five recent messages, five recent files, meetings), Messages and Files as Material tabs. Each sheet owns
/// one transient ViewModel. It loads when the sheet starts and detaches when the sheet closes; gathering goes on in the
/// shared service. After a recreation (rotation, process restore) a new ViewModel loads the same person from the
/// arguments.
/// </summary>
public sealed class PersonHubBottomSheet : BottomSheetDialogFragment
{
    private const string SheetTag = "person_hub";
    private const string ArgAddress = "address";
    private const string ArgName = "name";
    private const string ArgContactId = "contact_id";
    private const string ArgAccountId = "account_id";

    private const int MenuOpen = 1;
    private const int MenuSave = 2;
    private const int MenuOpenMail = 3;

    private readonly Dictionary<Guid, Bitmap?> _contactPictures = new();
    private PersonHubViewModel? _viewModel;
    private IDispatcher? _dispatcher;
    private AndroidSenderPictureProvider? _senderPictures;
    private IPictureStorageService? _pictureStorage;
    private AccountContact? _launchContact;
    private bool _loaded;
    private bool _detached;
    private bool _selectingTab;

    /// <summary>
    /// Opens the hub for a person over the activity. A hub that is already open is replaced. Nothing opens while the
    /// activity is saving its state or without an address and a contact.
    /// </summary>
    public static void Show(Fragment host, string? address, string? name, AccountContact? contact = null, Guid? accountId = null)
    {
        if (!host.IsAdded || host.Activity is not { IsFinishing: false } activity) return;
        Show(activity.SupportFragmentManager, address, name, contact, accountId);
    }

    public static void Show(FragmentManager manager, string? address, string? name, AccountContact? contact = null, Guid? accountId = null)
    {
        if (manager.IsStateSaved || manager.IsDestroyed) return;
        if (string.IsNullOrWhiteSpace(address) && contact is null) return;

        if (manager.FindFragmentByTag(SheetTag) is DialogFragment existing) existing.DismissAllowingStateLoss();

        var arguments = new Bundle();
        arguments.PutString(ArgAddress, address?.Trim());
        arguments.PutString(ArgName, name?.Trim());
        if (contact is not null) arguments.PutString(ArgContactId, contact.Id.ToString());
        if (accountId is { } account) arguments.PutString(ArgAccountId, account.ToString());

        var sheet = new PersonHubBottomSheet { Arguments = arguments, _launchContact = contact };
        sheet.Show(manager, SheetTag);
        s_openArguments = arguments;
    }

    // MainActivity does not restore fragments from saved state, so an open hub is shown again for the same person after
    // the activity is recreated (rotation, dark mode).
    private static Bundle? s_openArguments;

    public static void ReopenAfterRecreation(FragmentManager manager)
    {
        if (s_openArguments is not { } arguments || manager.IsStateSaved || manager.IsDestroyed) return;
        if (manager.FindFragmentByTag(SheetTag) is not null) return;
        var sheet = new PersonHubBottomSheet { Arguments = arguments };
        sheet.Show(manager, SheetTag);
    }

    public override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (MainApplication.Services is not { } services) return;
        _viewModel = services.GetRequiredService<PersonHubViewModel>();
        _dispatcher = services.GetRequiredService<IDispatcher>();
        _senderPictures = services.GetService<AndroidSenderPictureProvider>();
        _pictureStorage = services.GetService<IPictureStorageService>();
        _viewModel.CloseRequested += ViewModelCloseRequested;
    }

    public override View? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        => inflater.Inflate(Resource.Layout.person_hub_sheet, container, false);

    public override void OnViewCreated(View view, Bundle? savedInstanceState)
    {
        base.OnViewCreated(view, savedInstanceState);
        if (_viewModel is not { } viewModel || _dispatcher is not { } dispatcher) return;
        var context = view.RequireContext();
        var binder = new ViewBinder(BindingLifetime.ForViewLifecycle(this), dispatcher, ReportError);
        BindHeader(view, context, binder, viewModel);
        BindTabs(view, context, binder, viewModel);
        BindOverview(view, context, binder, viewModel);
        BindMessages(view, context, binder, viewModel);
        BindFiles(view, context, binder, viewModel);
    }

    public override void OnStart()
    {
        base.OnStart();
        if (_viewModel is null)
        {
            DismissAllowingStateLoss();
            return;
        }

        if (Dialog is BottomSheetDialog dialog && View is { } content && content.Context is { } context)
        {
            int screen = context.Resources?.DisplayMetrics?.HeightPixels ?? 0;
            int height = (int)(screen * WinoColors.Fraction(context, Resource.Fraction.wino_m3_briefing_sheet_screen_fraction));
            if (content.Parent is View container && container.LayoutParameters is { } layout && layout.Height != height)
            {
                layout.Height = height;
                container.LayoutParameters = layout;
            }
            dialog.Behavior.PeekHeight = height;
            dialog.Behavior.SkipCollapsed = true;
            dialog.Behavior.State = BottomSheetBehavior.StateExpanded;
        }

        if (!_loaded)
        {
            _loaded = true;
            Load();
        }
    }

    public override void OnDismiss(IDialogInterface dialog)
    {
        base.OnDismiss(dialog);
        if (ReferenceEquals(Arguments, s_openArguments) && Activity is not { IsChangingConfigurations: true }) s_openArguments = null;
        DetachViewModel();
    }

    public override void OnDestroy()
    {
        DetachViewModel();
        base.OnDestroy();
    }

    private void Load()
    {
        if (_viewModel is not { } viewModel) return;
        var arguments = Arguments;
        var address = arguments?.GetString(ArgAddress);
        var name = arguments?.GetString(ArgName);
        Guid? accountId = Guid.TryParse(arguments?.GetString(ArgAccountId), out var account) ? account : null;
        var contact = _launchContact;
        // After a recreation only the id survives; the hub reads the contact by id and falls back to the address.
        if (contact is null && Guid.TryParse(arguments?.GetString(ArgContactId), out var contactId))
            contact = new AccountContact { Id = contactId, DisplayName = name ?? string.Empty };
        Run(viewModel.LoadAsync(address, name, contact, accountId));
    }

    private void DetachViewModel()
    {
        if (_detached || _viewModel is not { } viewModel) return;
        _detached = true;
        viewModel.CloseRequested -= ViewModelCloseRequested;
        viewModel.Detach();
    }

    private void ViewModelCloseRequested(object? sender, EventArgs args)
    {
        if (IsAdded) DismissAllowingStateLoss();
    }

    // ---- Header ----

    private void BindHeader(View view, Context context, ViewBinder binder, PersonHubViewModel viewModel)
    {
        var avatar = view.Require<WinoContactPicture>(Resource.Id.person_hub_avatar);
        avatar.Size = WinoTokens.Dp(context, Resource.Dimension.wino_person_hub_avatar);
        var name = view.Require<TextView>(Resource.Id.person_hub_name);
        AndroidX.Core.View.ViewCompat.SetAccessibilityHeading(name, true);
        binder.Text(name, viewModel, nameof(PersonHubViewModel.DisplayName), static vm => vm.DisplayName);
        var secondary = view.Require<TextView>(Resource.Id.person_hub_secondary);
        binder.Text(secondary, viewModel, nameof(PersonHubViewModel.SecondaryLine), static vm => vm.SecondaryLine);
        binder.Visible(secondary, viewModel, nameof(PersonHubViewModel.SecondaryLine), static vm => !string.IsNullOrWhiteSpace(vm.SecondaryLine));
        var address = view.Require<TextView>(Resource.Id.person_hub_address);
        binder.Bind(viewModel, nameof(PersonHubViewModel.PrimaryAddress), static vm => vm.PrimaryAddress, value =>
        {
            bool same = string.Equals(value, viewModel.DisplayName, StringComparison.OrdinalIgnoreCase);
            address.Text = value ?? string.Empty;
            address.Visibility = string.IsNullOrWhiteSpace(value) || same ? ViewStates.Gone : ViewStates.Visible;
        });
        binder.Visible(view.Require<LinearProgressIndicator>(Resource.Id.person_hub_loading), viewModel, nameof(PersonHubViewModel.IsLoading), static vm => vm.IsLoading);
        view.Require<LinearProgressIndicator>(Resource.Id.person_hub_loading).SetIndicatorColor(WinoColors.Accent(context));

        void UpdatePicture()
        {
            avatar.SetIdentity(viewModel.DisplayName, string.IsNullOrWhiteSpace(viewModel.PrimaryAddress) ? viewModel.DisplayName : viewModel.PrimaryAddress);
            avatar.Image = PeopleViews.LoadPicture(_pictureStorage, _contactPictures, viewModel.Contact?.ContactPictureFileId, ReportError)
                ?? _senderPictures?.Get(viewModel.PrimaryAddress);
        }
        binder.Bind(viewModel, nameof(PersonHubViewModel.DisplayName), static vm => vm.DisplayName, _ => UpdatePicture());
        binder.Bind(viewModel, nameof(PersonHubViewModel.PrimaryAddress), static vm => vm.PrimaryAddress, _ => UpdatePicture());
        binder.Bind(viewModel, nameof(PersonHubViewModel.Contact), static vm => vm.Contact, _ => UpdatePicture());
        if (_senderPictures is { } pictures)
        {
            EventHandler<string?> changed = (_, changedAddress) => _ = binder.Dispatcher.ExecuteOnUIThread(() =>
            {
                if (binder.Scope.IsDisposed) return;
                if (changedAddress is null || string.Equals(changedAddress, viewModel.PrimaryAddress, StringComparison.OrdinalIgnoreCase)) UpdatePicture();
            });
            pictures.PictureChanged += changed;
            binder.Scope.Own(new ActionDisposable(() => pictures.PictureChanged -= changed));
        }
    }

    // ---- Tabs ----

    private void BindTabs(View view, Context context, ViewBinder binder, PersonHubViewModel viewModel)
    {
        var tabs = view.Require<TabLayout>(Resource.Id.person_hub_tabs);
        tabs.RemoveAllTabs();
        tabs.AddTab(tabs.NewTab().SetText(Translator.PersonHub_TabOverview));
        tabs.AddTab(tabs.NewTab().SetText(Translator.PersonHub_TabMessages));
        tabs.AddTab(tabs.NewTab().SetText(Translator.PersonHub_TabFiles));
        tabs.SetSelectedTabIndicatorColor(WinoColors.Accent(context));
        tabs.SetTabTextColors(WinoColors.SecondaryText(context), WinoColors.AccentText(context));

        EventHandler<TabLayout.TabSelectedEventArgs> selected = (_, args) =>
        {
            if (_selectingTab || args.Tab is not { } tab) return;
            if (Enum.IsDefined(typeof(PersonHubTab), tab.Position)) viewModel.SelectedTab = (PersonHubTab)tab.Position;
        };
        tabs.TabSelected += selected;
        binder.Scope.Own(new ActionDisposable(() => tabs.TabSelected -= selected));

        var overview = view.Require<View>(Resource.Id.person_hub_overview);
        var messages = view.Require<View>(Resource.Id.person_hub_messages_page);
        var files = view.Require<View>(Resource.Id.person_hub_files_page);
        binder.Bind(viewModel, nameof(PersonHubViewModel.SelectedTab), static vm => vm.SelectedTab, tab =>
        {
            int index = (int)tab;
            if (tabs.SelectedTabPosition != index && tabs.GetTabAt(index) is { } target)
            {
                _selectingTab = true;
                try { target.Select(); }
                finally { _selectingTab = false; }
            }
            overview.Visibility = tab == PersonHubTab.Overview ? ViewStates.Visible : ViewStates.Gone;
            messages.Visibility = tab == PersonHubTab.Messages ? ViewStates.Visible : ViewStates.Gone;
            files.Visibility = tab == PersonHubTab.Files ? ViewStates.Visible : ViewStates.Gone;
        });
    }

    // ---- Overview ----

    private void BindOverview(View view, Context context, ViewBinder binder, PersonHubViewModel viewModel)
    {
        double glyph = WinoTokens.Dp(context, Resource.Dimension.wino_m3_glyph_small);
        var send = view.Require<MaterialButton>(Resource.Id.person_hub_send);
        send.Text = Translator.ContactAction_SendMail;
        send.Icon = WinoIcons.Drawable(context, WinoIconGlyph.Mail, glyph, WinoColors.AccentText(context));
        binder.Command(send, viewModel.SendMailCommand);

        var open = view.Require<MaterialButton>(Resource.Id.person_hub_open_contact);
        open.Text = Translator.PersonHub_OpenInContacts;
        open.Icon = WinoIcons.Drawable(context, WinoIconGlyph.Person, glyph, WinoColors.AccentText(context));
        WinoMaterialAccent.Tint(open, filled: false);
        binder.Command(open, viewModel.OpenInContactsCommand);
        binder.Visible(open, viewModel, nameof(PersonHubViewModel.IsSavedContact), static vm => vm.IsSavedContact);

        var add = view.Require<MaterialButton>(Resource.Id.person_hub_add_contact);
        add.Text = Translator.PersonHub_AddToContacts;
        add.Icon = WinoIcons.Drawable(context, WinoIconGlyph.PersonAdd, glyph, WinoColors.AccentText(context));
        WinoMaterialAccent.Tint(add, filled: false);
        binder.Command(add, viewModel.AddToContactsCommand);
        binder.Visible(add, viewModel, nameof(PersonHubViewModel.IsSavedContact), static vm => !vm.IsSavedContact);

        var contactHeader = Subheader(view, Resource.Id.person_hub_contact_header, Translator.PersonHub_ContactSection);
        binder.Visible(contactHeader, viewModel, nameof(PersonHubViewModel.HasContactLines), static vm => vm.HasContactLines);
        var lines = List(view, binder, Resource.Id.person_hub_contact_lines, ContactLineAdapter(viewModel));
        binder.Visible(lines, viewModel, nameof(PersonHubViewModel.HasContactLines), static vm => vm.HasContactLines);

        Subheader(view, Resource.Id.person_hub_recent_messages_header, Translator.PersonHub_RecentMessages);
        var recentMessages = MessageAdapter(viewModel, viewModel.RecentMessages);
        List(view, binder, Resource.Id.person_hub_recent_messages, recentMessages);
        RebindOnAccountNames(binder, viewModel, recentMessages);
        var messagesEmpty = view.Require<TextView>(Resource.Id.person_hub_recent_messages_empty);
        binder.Text(messagesEmpty, viewModel, nameof(PersonHubViewModel.MessagesEmptyText), static vm => vm.MessagesEmptyText);
        binder.BindAny(viewModel, static vm => !vm.HasMessages && !vm.IsLoading, empty => messagesEmpty.Visibility = empty ? ViewStates.Visible : ViewStates.Gone);
        var seeAllMessages = view.Require<MaterialButton>(Resource.Id.person_hub_see_all_messages);
        seeAllMessages.Text = Translator.PersonHub_SeeAllMessages;
        WinoMaterialAccent.Tint(seeAllMessages, filled: false);
        binder.Click(seeAllMessages, () => viewModel.SelectedTab = PersonHubTab.Messages);
        binder.Collection(viewModel.Messages, () => seeAllMessages.Visibility = viewModel.Messages.Count > viewModel.RecentMessages.Count ? ViewStates.Visible : ViewStates.Gone);

        Subheader(view, Resource.Id.person_hub_recent_files_header, Translator.PersonHub_RecentFiles);
        var status = view.Require<TextView>(Resource.Id.person_hub_recent_files_status);
        binder.Text(status, viewModel, nameof(PersonHubViewModel.GatherStatusText), static vm => vm.GatherStatusText);
        binder.Visible(status, viewModel, nameof(PersonHubViewModel.GatherStatusText), static vm => !string.IsNullOrEmpty(vm.GatherStatusText));
        var recentFiles = FileAdapter(viewModel, viewModel.RecentFiles);
        List(view, binder, Resource.Id.person_hub_recent_files, recentFiles);
        RebindOnAccountNames(binder, viewModel, recentFiles);
        var filesEmpty = view.Require<TextView>(Resource.Id.person_hub_recent_files_empty);
        binder.Text(filesEmpty, viewModel, nameof(PersonHubViewModel.FilesEmptyText), static vm => vm.FilesEmptyText);
        // While gathering the status line already says so; the empty text would repeat it.
        binder.BindAny(viewModel, static vm => !vm.HasFiles && !vm.IsLoading && !vm.IsGathering, empty => filesEmpty.Visibility = empty ? ViewStates.Visible : ViewStates.Gone);
        var seeAllFiles = view.Require<MaterialButton>(Resource.Id.person_hub_see_all_files);
        seeAllFiles.Text = Translator.PersonHub_SeeAllFiles;
        WinoMaterialAccent.Tint(seeAllFiles, filled: false);
        binder.Click(seeAllFiles, () => viewModel.SelectedTab = PersonHubTab.Files);
        binder.Collection(viewModel.Files, () => seeAllFiles.Visibility = viewModel.Files.Count > viewModel.RecentFiles.Count ? ViewStates.Visible : ViewStates.Gone);

        var meetingsHeader = Subheader(view, Resource.Id.person_hub_meetings_header, Translator.PersonHub_Meetings);
        binder.Visible(meetingsHeader, viewModel, nameof(PersonHubViewModel.HasMeetings), static vm => vm.HasMeetings);
        var meetings = List(view, binder, Resource.Id.person_hub_meetings, MeetingAdapter(viewModel));
        binder.Visible(meetings, viewModel, nameof(PersonHubViewModel.HasMeetings), static vm => vm.HasMeetings);
    }

    // ---- Messages ----

    private void BindMessages(View view, Context context, ViewBinder binder, PersonHubViewModel viewModel)
    {
        var messages = MessageAdapter(viewModel, viewModel.Messages);
        List(view, binder, Resource.Id.person_hub_messages, messages);
        RebindOnAccountNames(binder, viewModel, messages);
        var empty = view.Require<TextView>(Resource.Id.person_hub_messages_empty);
        binder.Text(empty, viewModel, nameof(PersonHubViewModel.MessagesEmptyText), static vm => vm.MessagesEmptyText);
        binder.BindAny(viewModel, static vm => !vm.HasMessages && !vm.IsLoading, show => empty.Visibility = show ? ViewStates.Visible : ViewStates.Gone);
    }

    // ---- Files ----

    private void BindFiles(View view, Context context, ViewBinder binder, PersonHubViewModel viewModel)
    {
        var progress = view.Require<View>(Resource.Id.person_hub_files_progress);
        binder.Visible(progress, viewModel, nameof(PersonHubViewModel.IsGathering), static vm => vm.IsGathering);
        view.Require<CircularProgressIndicator>(Resource.Id.person_hub_files_spinner).SetIndicatorColor(WinoColors.Accent(context));
        binder.Text(view.Require<TextView>(Resource.Id.person_hub_files_status), viewModel, nameof(PersonHubViewModel.GatherStatusText), static vm => vm.GatherStatusText);

        var files = FileAdapter(viewModel, viewModel.Files);
        List(view, binder, Resource.Id.person_hub_files, files);
        RebindOnAccountNames(binder, viewModel, files);
        var empty = view.Require<TextView>(Resource.Id.person_hub_files_empty);
        binder.Text(empty, viewModel, nameof(PersonHubViewModel.FilesEmptyText), static vm => vm.FilesEmptyText);
        binder.BindAny(viewModel, static vm => !vm.HasFiles && !vm.IsLoading, show => empty.Visibility = show ? ViewStates.Visible : ViewStates.Gone);

        var older = view.Require<MaterialButton>(Resource.Id.person_hub_look_older);
        older.Text = Translator.PersonHub_LookInOlderMail;
        WinoMaterialAccent.Tint(older, filled: false);
        binder.Command(older, viewModel.LookInOlderMailCommand);
        binder.Visible(older, viewModel, nameof(PersonHubViewModel.HasMoreToSearch), static vm => vm.HasMoreToSearch);
    }

    // ---- Rows ----

    private PersonHubListAdapter<PersonHubContactLineViewModel> ContactLineAdapter(PersonHubViewModel viewModel)
        => new(viewModel.ContactLines, Resource.Layout.person_hub_contact_row,
            bind: (row, line, _) =>
            {
                var context = row.RequireContext();
                var glyph = row.Require<TextView>(Resource.Id.person_hub_line_glyph);
                WinoIcons.Apply(glyph, line.Kind switch
                {
                    PersonHubContactLineKind.Phone => WinoIconGlyph.Phone,
                    PersonHubContactLineKind.PostalAddress => WinoIconGlyph.Location,
                    _ => WinoIconGlyph.Mail
                }, WinoTokens.Dp(context, Resource.Dimension.wino_m3_glyph));
                glyph.SetTextColor(WinoColors.SecondaryText(context));
                row.Require<TextView>(Resource.Id.person_hub_line_value).Text = line.Value;
                var label = row.Require<TextView>(Resource.Id.person_hub_line_label);
                label.Text = line.Label;
                label.Visibility = string.IsNullOrEmpty(line.Label) ? ViewStates.Gone : ViewStates.Visible;
                var copy = row.Require<ImageButton>(Resource.Id.person_hub_line_copy);
                copy.ContentDescription = line.CopyActionText;
                TooltipCompat.SetTooltipText(copy, line.CopyActionText);
                row.ContentDescription = line.ToString();
            },
            created: (row, current) =>
            {
                var context = row.RequireContext();
                var copy = row.Require<ImageButton>(Resource.Id.person_hub_line_copy);
                copy.SetImageDrawable(WinoIcons.Drawable(context, WinoIconGlyph.Copy, WinoTokens.Dp(context, Resource.Dimension.wino_person_hub_glyph), WinoColors.SecondaryText(context)));
                void CopyLine() { if (current() is { } line) Run(viewModel.CopyAddressCommand.ExecuteAsync(line.Value)); }
                copy.Click += (_, _) => CopyLine();
                row.Click += (_, _) => CopyLine();
            });

    private PersonHubListAdapter<PersonHubMessageRowViewModel> MessageAdapter(PersonHubViewModel viewModel, System.Collections.ObjectModel.ObservableCollection<PersonHubMessageRowViewModel> items)
    {
        var adapter = new PersonHubListAdapter<PersonHubMessageRowViewModel>(items, Resource.Layout.person_hub_message_row,
            bind: (row, message, _) =>
            {
                var context = row.RequireContext();
                var sender = row.Require<TextView>(Resource.Id.person_hub_message_sender);
                sender.Text = message.SenderName;
                sender.SetTypeface(null, message.IsRead ? TypefaceStyle.Normal : TypefaceStyle.Bold);
                var attachment = row.Require<TextView>(Resource.Id.person_hub_message_attachment);
                attachment.Visibility = message.HasAttachments ? ViewStates.Visible : ViewStates.Gone;
                if (message.HasAttachments)
                {
                    WinoIcons.Apply(attachment, WinoIconGlyph.Attachment, WinoTokens.Dp(context, Resource.Dimension.wino_person_hub_glyph_inline));
                    attachment.SetTextColor(WinoColors.SecondaryText(context));
                }
                row.Require<TextView>(Resource.Id.person_hub_message_date).Text = message.DateText;
                var subject = row.Require<TextView>(Resource.Id.person_hub_message_subject);
                subject.Text = message.Subject;
                subject.SetTextColor(message.IsRead ? WinoColors.PrimaryText(context) : WinoColors.AccentText(context));
                var preview = row.Require<TextView>(Resource.Id.person_hub_message_preview);
                preview.Text = message.PreviewText;
                preview.Visibility = string.IsNullOrWhiteSpace(message.PreviewText) ? ViewStates.Gone : ViewStates.Visible;
                var account = row.Require<TextView>(Resource.Id.person_hub_message_account);
                bool showAccount = viewModel.ShowAccountNames && !string.IsNullOrWhiteSpace(message.AccountName);
                account.Text = showAccount ? message.AccountName : string.Empty;
                account.Visibility = showAccount ? ViewStates.Visible : ViewStates.Gone;
                row.ContentDescription = showAccount ? $"{message}, {message.AccountName}" : message.ToString();
            },
            created: (row, current) => row.Click += (_, _) =>
            {
                if (current() is { } message) Run(viewModel.OpenMailCommand.ExecuteAsync(message));
            });
        return adapter;
    }

    private PersonHubListAdapter<PersonHubFileRowViewModel> FileAdapter(PersonHubViewModel viewModel, System.Collections.ObjectModel.ObservableCollection<PersonHubFileRowViewModel> items)
        => new(items, Resource.Layout.person_hub_file_row,
            bind: (row, file, _) =>
            {
                var context = row.RequireContext();
                AttachmentTiles.ApplyBadge(context, row.Require<TextView>(Resource.Id.person_hub_file_badge), file);
                row.Require<TextView>(Resource.Id.person_hub_file_name).Text = file.FileName;
                row.Require<TextView>(Resource.Id.person_hub_file_details).Text = $"{file.DetailsText} · {file.DateText}";
                var sourceText = string.Format(Translator.PersonHub_FileFromMail, file.MailSubject);
                if (viewModel.ShowAccountNames && !string.IsNullOrWhiteSpace(file.AccountName)) sourceText = $"{sourceText} · {file.AccountName}";
                row.Require<TextView>(Resource.Id.person_hub_file_source).Text = sourceText;
                row.Require<CircularProgressIndicator>(Resource.Id.person_hub_file_busy).Visibility = file.IsBusy ? ViewStates.Visible : ViewStates.Gone;
                row.Require<ImageButton>(Resource.Id.person_hub_file_more).Enabled = !file.IsBusy;
                row.Enabled = !file.IsBusy;
                row.ContentDescription = $"{file.FileName}, {file.DetailsText}, {file.DateText}, {sourceText}";
            },
            created: (row, current) =>
            {
                var context = row.RequireContext();
                row.Require<CircularProgressIndicator>(Resource.Id.person_hub_file_busy).SetIndicatorColor(WinoColors.Accent(context));
                var more = row.Require<ImageButton>(Resource.Id.person_hub_file_more);
                more.SetImageDrawable(WinoIcons.Drawable(context, WinoIconGlyph.More, WinoTokens.Dp(context, Resource.Dimension.wino_person_hub_glyph), WinoColors.SecondaryText(context)));
                more.ContentDescription = Translator.More;
                TooltipCompat.SetTooltipText(more, Translator.More);
                row.Click += (_, _) =>
                {
                    if (current() is { IsBusy: false } file) Run(viewModel.OpenFileCommand.ExecuteAsync(file));
                };
                more.Click += (_, _) =>
                {
                    if (current() is not { IsBusy: false } file) return;
                    var popup = new PopupMenu(context, more);
                    popup.Menu.Add(0, MenuOpen, 0, Translator.Buttons_Open);
                    popup.Menu.Add(0, MenuSave, 1, Translator.Buttons_Save);
                    popup.Menu.Add(0, MenuOpenMail, 2, Translator.PersonHub_OpenSourceMail);
                    popup.MenuItemClick += (_, args) =>
                    {
                        switch (args.Item?.ItemId)
                        {
                            case MenuOpen: Run(viewModel.OpenFileCommand.ExecuteAsync(file)); break;
                            case MenuSave: Run(viewModel.SaveFileCommand.ExecuteAsync(file)); break;
                            case MenuOpenMail: Run(viewModel.OpenFileMailCommand.ExecuteAsync(file)); break;
                        }
                    };
                    popup.Show();
                };
            });

    private PersonHubListAdapter<PersonHubMeetingRowViewModel> MeetingAdapter(PersonHubViewModel viewModel)
    {
        PersonHubListAdapter<PersonHubMeetingRowViewModel>? adapter = null;
        adapter = new PersonHubListAdapter<PersonHubMeetingRowViewModel>(viewModel.Meetings, Resource.Layout.person_hub_meeting_row,
            bind: (row, meeting, position) =>
            {
                var context = row.RequireContext();
                var items = adapter!.Items;
                bool firstOfGroup = position == 0 || position > items.Count - 1 || items[position - 1].IsUpcoming != meeting.IsUpcoming;
                var group = row.Require<TextView>(Resource.Id.person_hub_meeting_group);
                group.Text = meeting.GroupTitle;
                group.SetTextColor(WinoColors.SecondaryText(context));
                group.Visibility = firstOfGroup ? ViewStates.Visible : ViewStates.Gone;
                row.Require<TextView>(Resource.Id.person_hub_meeting_title).Text = meeting.Title;
                var organizer = row.Require<TextView>(Resource.Id.person_hub_meeting_organizer);
                organizer.Visibility = meeting.IsPersonOrganizer ? ViewStates.Visible : ViewStates.Gone;
                organizer.Text = Translator.PersonHub_OrganizerBadge;
                row.Require<TextView>(Resource.Id.person_hub_meeting_when).Text = meeting.WhenText;
                var whereText = string.Join(" · ", new[] { meeting.Location, meeting.CalendarName }.Where(static part => !string.IsNullOrWhiteSpace(part)));
                var where = row.Require<TextView>(Resource.Id.person_hub_meeting_where);
                where.Text = whereText;
                where.Visibility = string.IsNullOrEmpty(whereText) ? ViewStates.Gone : ViewStates.Visible;
                row.Require<View>(Resource.Id.person_hub_meeting_body).ContentDescription = meeting.IsPersonOrganizer
                    ? $"{meeting}, {Translator.PersonHub_OrganizerBadge}"
                    : meeting.ToString();
            },
            created: (row, current) =>
            {
                var context = row.RequireContext();
                var organizer = row.Require<TextView>(Resource.Id.person_hub_meeting_organizer);
                var fill = new GradientDrawable();
                fill.SetCornerRadius(WinoTokens.PxF(context, Resource.Dimension.wino_person_hub_badge_radius));
                fill.SetColor(WinoColors.SubtleFill(context));
                organizer.Background = fill;
                organizer.SetTextColor(WinoColors.AccentText(context));
                row.Require<View>(Resource.Id.person_hub_meeting_body).Click += (_, _) =>
                {
                    if (current() is { } meeting) Run(viewModel.OpenMeetingCommand.ExecuteAsync(meeting));
                };
            },
            rebindNeighbours: true);
        return adapter;
    }

    // ---- Helpers ----

    private static TextView Subheader(View view, int id, string text)
    {
        var header = view.Require<TextView>(id);
        header.Text = text;
        header.SetTextColor(WinoColors.AccentText(view.RequireContext()));
        AndroidX.Core.View.ViewCompat.SetAccessibilityHeading(header, true);
        return header;
    }

    private static RecyclerView List<T>(View view, ViewBinder binder, int id, PersonHubListAdapter<T> adapter) where T : class
    {
        var list = view.Require<RecyclerView>(id);
        list.SetLayoutManager(new LinearLayoutManager(view.RequireContext()));
        list.SetItemAnimator(null);
        list.SetAdapter(adapter);
        adapter.Attach();
        binder.Scope.Own(new ActionDisposable(() =>
        {
            adapter.Detach();
            list.SetAdapter(null);
        }));
        return list;
    }

    private static void RebindOnAccountNames<T>(ViewBinder binder, PersonHubViewModel viewModel, PersonHubListAdapter<T> adapter) where T : class
        => binder.Bind(viewModel, nameof(PersonHubViewModel.ShowAccountNames), static vm => vm.ShowAccountNames, _ => adapter.RebindAll());

    private static void ReportError(Exception exception) => Serilog.Log.Error(exception, "The person hub failed.");

    private static void Run(Task? task) => PeopleViews.Observe(task, ReportError);
}
