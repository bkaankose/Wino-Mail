using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Services.Interfaces;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Signature and Encryption (Windows SignatureAndEncryptionPage): the user's and the recipients' S/MIME certificates,
/// then the user's and other people's OpenPGP keys, one expander for each list.
/// </summary>
public sealed class SignatureAndEncryptionPageViewController(SignatureAndEncryptionPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<SignatureAndEncryptionPageViewModel>(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;
        AddIntro(Translator.SecurityItems_Intro);

        if (vm.IsSmimeAvailable)
        {
            AddGroup("S/MIME",
                new SecurityItemGroupSection(vm.PersonalCertificates, WinoIconGlyph.Certificate, Bind).View,
                new SecurityItemGroupSection(vm.RecipientCertificates, WinoIconGlyph.People, Bind).View);
        }

        var create = Bind.Button(Translator.SecurityItems_CreateKey, vm.CreateOpenPgpKeyCommand, primary: true, icon: WinoIconGlyph.Add);
        Bind.Visible(create, vm, nameof(vm.CanCreateOpenPgpKey), s => s.CanCreateOpenPgpKey);
        AddGroup("OpenPGP",
            new SecurityItemGroupSection(vm.OwnKeys, WinoIconGlyph.Key, Bind, create).View,
            new SecurityItemGroupSection(vm.PublicKeys, WinoIconGlyph.PeopleLink, Bind).View);
#if DEBUG
        SmimeDebug.Current = new WeakReference<SignatureAndEncryptionPageViewModel>(vm);
#endif
    }

#if DEBUG
    /// <summary>
    /// Debug bridge commands for the store: <c>smime-list personal|recipient</c>, <c>smime-import &lt;path&gt; [password]</c>
    /// (use a self-signed test certificate made with openssl; never a real one) and <c>smime-remove &lt;thumbprint&gt;</c>.
    /// The password argument is passed through only and never echoed. For the open page: <c>security-list</c>,
    /// <c>security-create</c> and <c>security-item GROUP ACTION [INDEX]</c>, where ACTION is a command of the group or
    /// <c>expand</c> or <c>select</c> with an index. <c>pgp-import &lt;path&gt; [passphrase]</c> adds keys to the store.
    /// <c>sheet-fill TEXT...</c> types into the fields of the open sheet, in order.
    /// </summary>
    internal static class SmimeDebug
    {
        private static IServiceProvider Services => typeof(MacDebugBridge).GetField("_services", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)?.GetValue(null) as IServiceProvider
            ?? throw new InvalidOperationException("no service provider");

        private static ISmimeCertificateService Store => (ISmimeCertificateService)(Services.GetService(typeof(ISmimeCertificateService)) ?? throw new InvalidOperationException("no S/MIME service"));

        public static WeakReference<SignatureAndEncryptionPageViewModel>? Current { get; set; }

        private static SignatureAndEncryptionPageViewModel Page => Current is { } current && current.TryGetTarget(out var page) ? page : throw new InvalidOperationException("the page is not open");

        private static Dictionary<string, SecurityItemGroupViewModel> Groups
            => new[] { Page.PersonalCertificates, Page.RecipientCertificates, Page.OwnKeys, Page.PublicKeys }.ToDictionary(group => group.Id, StringComparer.OrdinalIgnoreCase);

        private static Task<string> RunItemAsync(string[] args)
        {
            var group = Groups[args[0]];
            var item = args.Length > 2 ? group.Items[int.Parse(args[2])] : null;
            var (command, parameter) = args[1].ToLowerInvariant() switch
            {
                "start" => (group.StartSelectionCommand, null),
                "cancel" => (group.CancelSelectionCommand, null),
                "all" => (group.ToggleSelectAllCommand, null),
                "import" => (group.ImportCommand, null),
                "exportselected" => (group.ExportSelectedCommand, null),
                "removeselected" => (group.RemoveSelectedCommand, null),
                "export" => (group.ExportItemCommand, item),
                "backup" => (group.BackUpItemCommand, item),
                "copy" => (group.CopyItemCommand, item),
                "remove" => (group.RemoveItemCommand, item),
                _ => ((System.Windows.Input.ICommand?)null, item)
            };
            if (command is null && item is not null)
            {
                if (args[1] == "expand") item.IsExpanded = !item.IsExpanded;
                else item.IsSelected = !item.IsSelected;
                return Task.FromResult("ok");
            }
            if (command?.CanExecute(parameter) != true) return Task.FromResult("disabled");
            command.Execute(parameter);
            return Task.FromResult("started");
        }

        public static void Register()
        {
            MacDebugBridge.Register("security-list", _ => Task.FromResult(string.Join("\n", Groups.Values.SelectMany(group => group.Items.Select((item, index) =>
                $"{group.Id} {index} {item.Name} | {item.Address} | {item.StatusText} | {item.Summary} | {item.Identifier}")
                .Prepend($"{group.Id}: {group.Items.Count} items, selecting={group.IsSelecting}, {group.SelectedText}")))));
            MacDebugBridge.Register("security-create", _ =>
            {
                Page.CreateOpenPgpKeyCommand.Execute(null);
                return Task.FromResult($"canCreate={Page.CanCreateOpenPgpKey}");
            });
            MacDebugBridge.Register("security-item", RunItemAsync);
            MacDebugBridge.Register("sheet-fill", args =>
            {
                var fields = new List<AppKit.NSTextField>();
                void Collect(AppKit.NSView view)
                {
                    if (view is AppKit.NSTextField { Editable: true, Hidden: false } field) fields.Add(field);
                    foreach (var child in view.Subviews) Collect(child);
                }
                foreach (var window in AppWindows.All().Where(window => window.IsVisible && window.GetType() == typeof(AppKit.NSWindow))) Collect(window.ContentView!);
                for (var index = 0; index < Math.Min(args.Length, fields.Count); index++)
                {
                    fields[index].StringValue = args[index];
                    Foundation.NSNotificationCenter.DefaultCenter.PostNotificationName(AppKit.NSControl.TextDidChangeNotification, fields[index]);
                }
                return Task.FromResult($"fields={fields.Count}");
            });
            MacDebugBridge.Register("pgp-import", async args =>
            {
                var result = ((IOpenPgpService)Services.GetService(typeof(IOpenPgpService))!).Import(await File.ReadAllBytesAsync(args[0]), args.Length > 1 ? args[1] : null);
                return $"{result.Status} {result.Keys.Count}";
            });
            MacDebugBridge.Register("smime-list", args =>
            {
                var purposes = args.Length > 0
                    ? new[] { args[0].Equals("recipient", StringComparison.OrdinalIgnoreCase) ? SmimeCertificatePurpose.Recipient : SmimeCertificatePurpose.Personal }
                    : new[] { SmimeCertificatePurpose.Personal, SmimeCertificatePurpose.Recipient };
                var lines = new List<string>();
                foreach (var purpose in purposes)
                {
                    foreach (var certificate in Store.GetCertificates(purpose))
                    {
                        using (certificate) lines.Add($"{purpose} {certificate.Thumbprint} {certificate.NotAfter:yyyy-MM-dd} {certificate.Subject}");
                    }
                }
                return Task.FromResult(lines.Count == 0 ? "empty" : string.Join("\n", lines));
            });

            MacDebugBridge.Register("smime-import", async args =>
            {
                if (args.Length == 0) return "usage: smime-import <path> [password] [personal|recipient]";
                var path = args[0];
                var password = args.Length > 1 ? args[1] : null;
                var purpose = args.Length > 2 && args[2].Equals("recipient", StringComparison.OrdinalIgnoreCase) ? SmimeCertificatePurpose.Recipient : SmimeCertificatePurpose.Personal;
                var data = await File.ReadAllBytesAsync(path);
                Store.ImportCertificate(Path.GetExtension(path).ToLowerInvariant(), data, password, purpose);
                return $"imported {Path.GetFileName(path)} as {purpose}";
            });

            MacDebugBridge.Register("smime-remove", args =>
            {
                if (args.Length == 0) return Task.FromResult("usage: smime-remove <thumbprint> [personal|recipient]");
                var purposes = args.Length > 1
                    ? new[] { args[1].Equals("recipient", StringComparison.OrdinalIgnoreCase) ? SmimeCertificatePurpose.Recipient : SmimeCertificatePurpose.Personal }
                    : new[] { SmimeCertificatePurpose.Personal, SmimeCertificatePurpose.Recipient };
                foreach (var purpose in purposes) Store.RemoveCertificate(args[0], purpose);
                return Task.FromResult("ok");
            });
        }
    }
#endif
}
