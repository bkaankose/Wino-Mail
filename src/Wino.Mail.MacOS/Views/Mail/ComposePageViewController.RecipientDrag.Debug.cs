#if DEBUG
using AppKit;
using Foundation;
using Wino.Core.Domain.Enums;
using Wino.Mail.MacOS.Infrastructure;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// Debug-bridge commands for recipient drag and drop (#1322), which a bridge cannot start as a real drag:
/// <c>compose-recipients</c> (ViewModel collections and token fields), <c>compose-recipients-set to|cc|bcc ADDR,ADDR</c>
/// and <c>compose-rdrag SRC IDX[,IDX] TARGET INDEX [copy] [early|late|after]</c>, which runs the token field delegate
/// path of a drop. The mode orders the source field's own removal of the dragged tokens and its end-of-editing sync
/// around the drop: <c>early</c> before it, <c>late</c> right after it, <c>after</c> once the main queue has run.
/// </summary>
public sealed partial class ComposePageViewController
{
    private bool _debugRecipientCopy;

    private void RegisterRecipientDragDebugCommands()
    {
        MacDebugBridge.Register("compose-recipients", _ => OnUIAsync(DumpRecipients));
        MacDebugBridge.Register("compose-recipients-set", async args =>
        {
            if (args.Length < 2 || !Enum.TryParse<ComposerRecipientField>(args[0], true, out var field)) return "usage: compose-recipients-set to|cc|bcc ADDR,ADDR";
            await OnUIAsync(() => { ViewModel.GetRecipients(field).Clear(); return string.Empty; });
            await ViewModel.DropRecipientTextAsync(string.Join(' ', args[1..]), field, -1);
            await Task.Delay(300);
            return await OnUIAsync(DumpRecipients);
        });
        MacDebugBridge.Register("compose-rdrag", async args =>
        {
            if (args.Length < 4 || !Enum.TryParse<ComposerRecipientField>(args[0], true, out var sourceKind) || !Enum.TryParse<ComposerRecipientField>(args[2], true, out var targetKind))
                return "usage: compose-rdrag SRC IDX[,IDX] TARGET INDEX [copy] [early|late|after]";
            var indices = args[1].Split(',').Select(int.Parse).ToArray();
            var targetIndex = int.Parse(args[3]);
            var copy = args.Contains("copy");
            var mode = args.Contains("early") ? "early" : args.Contains("after") ? "after" : "late";
            var log = new List<string>();

            await OnUIAsync(() =>
            {
                var source = TokenFieldFor(sourceKind);
                var target = TokenFieldFor(targetKind);
                var tokens = ReadTokens(source).ToList();
                var dragged = indices.Where(index => index >= 0 && index < tokens.Count).Select(index => tokens[index]).ToArray();
                var pboard = NSPasteboard.FromName(NSPasteboardName.Drag.GetConstant()!.ToString());
                log.Add("write=" + WriteRecipientDrag(source, NSArray.FromNSObjects(dragged.Select(static address => (NSObject)new NSString(address)).ToArray()), pboard));

                var index = targetIndex;
                if (mode == "early")
                {
                    if (!copy)
                    {
                        RemoveTokensAt(source, indices);
                        if (ReferenceEquals(source, target)) index -= indices.Count(item => item < targetIndex);
                    }
                    ScheduleRecipientSync(source);
                }
                else if (mode == "late") ScheduleRecipientSync(source);

                var read = ReadRecipientDrop(target, pboard);
                _debugRecipientCopy = copy;
                var taken = TakeRecipientDrop(target, NSArray.FromNSObjects(read), (nuint)Math.Max(0, index));
                _debugRecipientCopy = false;
                log.Add($"read={read.Length} taken={taken} index={index}");

                if (mode == "late" && !copy) RemoveTokensAt(source, indices);
                return string.Empty;
            });

            if (mode == "after")
            {
                var ran = new TaskCompletionSource();
                NSApplication.SharedApplication.BeginInvokeOnMainThread(() => ran.TrySetResult());
                await ran.Task;
                await OnUIAsync(() =>
                {
                    var source = TokenFieldFor(sourceKind);
                    if (!copy) RemoveTokensAt(source, indices);
                    ScheduleRecipientSync(source);
                    return string.Empty;
                });
            }

            await Task.Delay(1200);
            return string.Join(' ', log) + "\n" + await OnUIAsync(DumpRecipients);
        });
    }

    private bool IsDebugRecipientCopy() => _debugRecipientCopy;

    private static void RemoveTokensAt(NSTokenField field, int[] indices)
    {
        var tokens = ReadTokens(field).ToList();
        foreach (var index in indices.Where(index => index >= 0 && index < tokens.Count).OrderDescending()) tokens.RemoveAt(index);
        field.ObjectValue = NSArray.FromNSObjects(tokens.Select(static address => (NSObject)new NSString(address)).ToArray());
    }

    private string DumpRecipients()
    {
        static string Join(IEnumerable<string?> items) => "[" + string.Join(", ", items) + "]";
        return $"vm to={Join(ViewModel.ToItems.Select(item => item.Address))} cc={Join(ViewModel.CCItems.Select(item => item.Address))} bcc={Join(ViewModel.BCCItems.Select(item => item.Address))}\n"
            + $"ui to={Join(ReadTokens(_toField))} cc={Join(ReadTokens(_ccField))} bcc={Join(ReadTokens(_bccField))} ccVisible={ViewModel.IsCCBCCVisible}";
    }
}
#endif
