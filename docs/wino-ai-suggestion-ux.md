# Local AI suggestions: UX research and decision

> The suggestion UI this document describes was removed on 10 Dec 2026 on every head (see "Local AI suggestions and the bundled model" in `docs/decisions.md`); it is kept as research for the per-page suggestions the owner designs later.

Status: research for the overnight plan of 10 Dec 2026 (package E). Sources checked online on **10 Dec 2026**.
The coordinator decides; this document changes no code.

Scope: how Wino shows what its local model found in text the user types (To Do quick add, calendar quick event,
typed times, event titles) and in mail (reader dates, missing attachment, commitments). The owner's constraints:
no pills inside the control; the page shows suggestions outside the control; no separate "Apply"/"Undo"
buttons; date and time are one detail, never two suggestions; one popup can show everything for approve, deny
or partial approve.

## 1. What other products do

### Quick add (typed text)

| Product | Pattern | Accept | Take back one detail | Turn off |
| --- | --- | --- | --- | --- |
| Todoist | Date words highlighted in the task name as you type; applied at once | Enter adds the task with the date | Click the highlighted word, or Backspace/Delete right after it; the words stay in the name | Settings > General > "Smart date recognition" |
| Microsoft To Do | Dates, times and repeats "recognize and highlight" in the title; applied at once | Enter | Cursor on the word + Backspace; word stays in the title | "Recognize dates and times in task titles" |
| TickTick | Date in the text sets the date and reminder; applied at once | Enter | Delete, or click the "recognized time" | Settings > General > Smart Recognition > "Smart Date Parsing"; option to remove the text from the name |
| Fantastical | Live event preview built as you type; you see what it "thinks you mean" before Return | Return | Edit the text; drag the preview; quotes keep words literal | (Core feature) |
| Things | Natural language only inside the When popover (Cmd+S, type "tues 8am", Return) | Return in the popover | Pick another date | (Only in popover) |
| Apple Reminders | iOS 13+: one suggestion in the QuickType bar; tap sets the date and removes the words. iOS 27: fills date, time, location itself, sometimes needs the tap | Tap suggestion | Do not tap / edit | Not separate |
| Google Tasks / Calendar | No native typed-date recognition found. A third-party Tasks add-on shows a preview under the title and never overrides a date picked by hand | Enter | Edit | Add-on |

Notes:
- Microsoft documents the false positive itself: in "buy food for April", April is a pet, yet it is set as the due
  date. Products accept occasional wrong fills because undo is one keystroke.
- Recognition runs when the item is created; Microsoft To Do does not re-parse in the details view.

### Mail (received and written)

| Product | Pattern | Accept / dismiss | Turn off |
| --- | --- | --- | --- |
| Apple Mail data detectors | Dates underlined; click opens a menu or popover to create an event or reminder | Click | Forum answers say not in Mail |
| Apple Mail "found in Mail" (Siri Suggestions) | Banner at the top of the message: "Add to Calendar" (Details to edit first) or "Ignore" / close | Add / Ignore | System Settings > Siri Suggestions > Mail |
| Gmail summary cards | Card at the top of purchase, event, bill and travel mail with action buttons ("Track package", "Remind me", add to calendar) | Button | Smart features personalization (off by default in the EEA, UK, Japan, Switzerland) |
| Google Calendar events from Gmail | Reservations added to the calendar automatically, private by default | Automatic | "Show events automatically created by Gmail" |
| Outlook Suggested Meetings (add-in) | Underlines meeting text; click opens a pop-up to create the event. Contextual add-ins are now retired; Outlook adds reservations automatically | Click | Uncheck the add-in |
| Gmail missing attachment | At send: you wrote "see attached" but nothing is attached; "Send anyway?" | Attach / Send anyway | Not separate |
| Outlook attachment reminder | At send, keyword based (also fires on signatures) | Attach / Send anyway | "Warn me when I send a message that may be missing an attachment" |
| Gmail Smart Compose | Grey inline completion; Tab accepts | Tab | Settings > General > Smart Compose |

### Platform guidance

- **TeachingTip (Microsoft):** "impermanent", not for information "critical to the experience"; avoid showing
  them "too often"; users read only 3 to 5 words. Not for status changes.
- **InfoBar (Microsoft):** for a changed app state the user acts on; not for "non-essential messages".
- **Popovers (Apple HIG):** appear "when people click or tap"; small; arrow points at the source; "Always save
  work when automatically closing"; not for warnings; on compact iPhone layouts use a sheet.
- **Popovers (GNOME HIG):** opened with a button they are attached to; not over a third of the window; Close or
  Done usually unnecessary; Esc closes.
- **Banners (GNOME HIG):** for ongoing states, not one-time messages.
- **WCAG 4.1.3 / ARIA:** status changes reach assistive technology "without moving focus"; `role=status` is
  polite; assertive only for urgent messages.
- **ARIA combobox pattern:** Escape closes the popup first and returns focus; the popup is not in the Tab order.
- **Platform announcements:** WinUI `AutomationPeer.RaiseNotificationEvent` with `MostRecent` (newest
  supersedes older); GTK 4.14 `Gtk.Accessible.announce` (priority); AppKit announcement notification.

### Standard patterns that emerge

1. **Apply at once, show it, one gesture takes it back.** Every leading quick-add app fills sure details without a
   confirm step. The undo is one keystroke (Backspace or click), never an "Undo" button.
2. **Show what was understood before commit.** Highlight (Todoist, To Do, TickTick) or a preview (Fantastical,
   the Tasks add-on). Enter commits as typed.
3. **Text never changes under the cursor.** Words are removed from the title only when the item is created
   (Reminders removes them on tap).
4. **Popovers open on a user action.** None of the products open a review popup by themselves while you type.
5. **Mail: passive marks plus an action row.** Underlined dates with a menu; one dismissible row or card at the
   top of the message. Nothing pops up.
6. **Attachment check blocks at send** with "Send anyway"; it has its own off switch in Outlook.
7. **A per-feature off switch** exists everywhere (Todoist, To Do, TickTick, Gmail, Outlook).
8. **A hand-picked value wins.** Detected text never overrides a value the user set.

Wino's Preview is pattern 1 + 2 with the highlight moved outside the control, as the owner requires. It is the
closest standard behaviour that fits the constraints.

## 2. The five variants

Ratings: ++ good, + fine, – weak, –– poor.

| | Strip | Tip | AutoFill | Review | **Preview** |
| --- | --- | --- | --- | --- | --- |
| What happens | Row of suggestions under the input; click to apply | TeachingTip on the input; action to apply | Sure details filled silently; tint only | Popup opens after 900 ms; nothing applied until approved | Sure details filled; one quiet line under the input; click opens Review; Esc / × takes back |
| Mouse | + one click per use | – click in a floating tip | ++ nothing to do | – popup over content, must close it | ++ nothing to do; click only to change |
| Touch | + targets OK | – tip may cover keyboard area | ++ | –– popup appears while the keyboard is up; Apple says sheet on phones | + 40 px line; Review becomes a sheet on phones |
| Keyboard | – Tab detour to apply | –– tip not reachable without focus theft | ++ Enter | – focus question every time | ++ Enter; Esc; Ctrl+. |
| Screen reader | + row readable | – transient, may vanish before read | –– change is silent unless announced | – popup interrupts, focus or not | ++ one polite announcement, line readable |
| Nagging | – asks for a click every task | –– Microsoft: not "too often" | ++ none | –– interrupts every detection | + one line, no question |
| Visual weight | – row of controls | – floating card | ++ minimal | –– largest | + one caption line |
| Daily use (many quick tasks) | – extra click each time | –– tiring | + fast but blind | –– slow | ++ fast and visible |
| Mistakes | ++ nothing applied unasked | + | –– wrong fill unseen until later | ++ nothing applied unasked | + visible before Enter; Esc fixes |
| Mixed languages | Shows nothing when not detected (all variants) | | | | |
| Fits platform guidance | + | – TeachingTip is for teaching | – (status must be perceivable) | – popover opens without a user action | ++ |

Short verdicts:
- **Strip:** safe but makes the user pay a click for every correct detection. Owner already disliked the Apply
  pattern.
- **Tip:** misuses TeachingTip (a teaching control, meant to be rare). Drop from consideration.
- **AutoFill:** right model, wrong feedback. A wrong date is invisible until the task appears. Good fallback only
  where the target field is visible next to the input (time pickers in dialogs).
- **Review:** right content, wrong trigger. A popover that opens by itself while typing breaks Apple's and GNOME's
  rule and costs a decision every time. Keep it as the panel Preview opens.
- **Preview:** the standard "apply, show, one-key undo" model with the highlight placed outside the control.

## 3. Recommendation

**Confirm Preview as the default (P1).** Reasons:
1. It matches what Todoist, Microsoft To Do and TickTick do (apply at once, one-key take back) and what
   Fantastical does (show the interpretation before Return), within the owner's no-pills rule.
2. Zero extra actions for a correct detection, which is the common case for people adding many tasks a day.
3. Mistakes are visible before Enter and Esc fixes them without touching the text.
4. The Review popup opens only on a user action, which satisfies Apple, GNOME and Microsoft guidance.
5. One polite announcement serves screen-reader users without focus changes.

Keep AutoFill as the fallback (P1 already says so), and use AutoFill-style direct filling (no preview line) where
the filled field is visible right next to the input, such as the typed-time box above the date and time pickers in
the snooze, send later and follow-up dialogs. A line saying "Friday, 09:00" above pickers that already show
Friday 09:00 is duplication.

Challenges to the plan, for the coordinator:
- **Per-feature switch.** Every product offers one. The AI Features switch also turns off Magika. Add a second
  toggle under it, "Suggest details as I type" (default on). Conflicts with D3's "one switch"; owner decides.
- **P11 commitment info bar.** Microsoft says InfoBar is not for non-essential messages. Close it on the next
  navigation or after the next send instead of leaving it until dismissed.
- **Review in Debug only.** Its 900 ms auto-open should stay in the Debug list only; never make it a shipping
  default.

## 4. Interaction spec changes for the shared model (plan section C)

### Behaviour

1. **Never change the input text while typing.** Words are removed from the title only at commit (Title item).
   This matches Todoist, To Do and Reminders and keeps the caret stable.
2. **Esc order follows the combobox pattern:** popup open → close it (keep toggles); else suggestion applied →
   take it back, keep text; else the old Esc. Document the same order for every head.
3. **Toggles in Review are live** (unchecking reverts that field at once). Closing the popup by Esc, Done or
   clicking outside keeps the current state (Apple: save on automatic close). No Cancel button.
4. **Opt back in after Esc.** After a dismissal nothing fills again for that input (plan rule), but Ctrl+. still
   opens Review with the current detections unchecked, so the user can re-accept one.
5. **Commit feedback replaces post-commit undo.** The created task row shows its due date and repeat at once;
   the screen reader hears "Task added, due tomorrow at 20:00." A wrong date is fixed like any edit.
6. **Enter before analysis finishes** still applies sure items (`FlushAsync`); unsure items are never applied at
   commit.
7. **Edits remove items naturally.** If the user deletes or changes the source words, the item disappears with
   the next analysis. This replaces the Backspace-on-highlight gesture of other apps.

### Keyboard

| Key | In the input | In Review |
| --- | --- | --- |
| Enter | Commit (as before) | Close, keep |
| Esc | See order above | Close, keep, focus back to the input |
| Ctrl+. or Alt+Down | Open Review | – |
| Up / Down | – | Move between rows |
| Space | – | Toggle row |
| Tab | Never captured; preview line is the next stop | Not in the page tab order while closed |

macOS: Cmd+. and Esc. Linux: Ctrl+. and Esc.

### Timing

| Event | Timing |
| --- | --- |
| Analysis | 400 ms after the last key; newer cancels older (as planned) |
| Line appears | When the first result arrives; fade in 120 ms (none with animations off) |
| Line updates | Replace content in place; never blank the line between "8" → "8p" → "8pm". Keep the old line until the new result is ready |
| Line disappears | At once when no sure or unsure item is left |
| Announcement | 1 s after the text is stable, once per summary text (not per signature, so "tomorrow" → "tomorrow 8pm" announces the new value once) |
| Field tint | 1.5 s fade, only when the target field is visible |

### Screen readers

- Windows: `RaiseNotificationEvent(ActionCompleted, MostRecent, text, "wino-suggestion")` so stale announcements
  are dropped. Linux: `Gtk.Accessible.announce` with medium priority. macOS: announcement request, medium
  priority. Do not also set a live setting on the line (double reading).
- Wording (short; users read 3 to 5 words):
  - Sure: "Due tomorrow at 20:00. Escape removes it."
  - Several: "Due tomorrow at 20:00, repeats weekly. Escape removes them."
  - Unsure: "Did you mean tomorrow at 20:00? Control period to review."
  - Commit: "Task added, due tomorrow at 20:00."
- Line name: "Found details: due tomorrow at 20:00. Review." The × button: "Don't use these details".
- Review popup name: "Found details". Rows: "When, tomorrow at 20:00, from 'tmrw 8pm', checked".

### Visuals

- Line: caption style, field icon then value in primary text, values joined with " · ", chevron at the end,
  subtle × button. The sparkle (secondary, 14 px) marks the origin once at the line start; no accent colour on the
  line (accent is reserved for primary actions and selection in the design guideline).
- Unsure line: secondary text "Did you mean …?"; nothing filled; clicking opens Review with rows unchecked.
- **No layout shift:** the line must not push the Add button, the list or the flyout's buttons. Reserve the slot
  while the input has focus and text, or float the line over the content below.
- Min height 32 px, 40 px on touch. Truncate with an ellipsis; the full text is in the tooltip and the name.
- Review popup: Flyout under the input (above if no room), 320 px, arrow toward the input; rows with check box,
  icon, label, value and the quoted source text; footer "Done". On iPhone and Android phones use a bottom sheet.
- No "Apply" or "Undo" wording in Preview.

### Mail

- Reader action row above the message (like Apple's banner and Gmail's cards): sure items only, × dismisses for
  that message, never takes focus. Underlined dates keep their menu (Apple data detectors).
- Missing attachment: blocking draft check with "Attach files" / "Send anyway", as Gmail and Outlook do. Quote the
  phrase that triggered it ("You wrote 'see attached'"). Ignore the signature and quoted text, which is a known
  Outlook false positive.

## Sources (checked 10 Dec 2026)

- Todoist, smart date recognition: https://todoist.com/help/articles/turn-smart-date-recognition-on-or-off-63WfIr
- Microsoft To Do, smart due date recognition: https://support.microsoft.com/en-us/ToDo/smart-due-date-reminder-recognition-in-microsoft-to-do
- TickTick, smart date parsing: https://help.ticktick.com/articles/7055782422935240704 and https://blog.ticktick.com/2016/04/12/ticktick-270-a-new-breakthrough-with-city/
- Fantastical, adding events: https://flexibits.com/fantastical/help/adding-events-and-tasks ; preview before Return: https://daringfireball.net/linked/2025/06/03/event-creation-still-largely-feels-like-an-unsolved-ui-problem
- Things, natural language in When: https://culturedcode.com/things/support/articles/9780167/
- Apple Reminders suggestion (iOS 13): https://macstories.net/stories/ios-and-ipados-13-the-macstories-review/12 ; iOS 27: https://www.macrumors.com/guide/ios-27-calendar-reminders/
- Google Tasks add-on preview: https://tasksboard.com/blog/google-tasks-natural-language-dates
- Apple Mail, information found in Mail: https://support.apple.com/guide/mail/mlhleed80167 ; Calendar Siri Suggestions: https://support.apple.com/guide/calendar/iclc121e66ee/mac ; data detectors: https://support.apple.com/guide/mac-help/mh35744
- Gmail summary cards: https://blog.google/products/gmail/new-gmail-summary-cards/ and https://support.google.com/mail/answer/15195630
- Google Calendar events from Gmail: https://support.google.com/calendar/answer/6084018
- Outlook Suggested Meetings add-in: https://kb.wisc.edu/55738 ; events from email: https://support.microsoft.com/en-us/outlook/automatically-add-events-from-your-email-to-your-calendar
- Gmail attachment prompt (user reports): https://labnol.org/internet/gmail-attachment-reminder/31959
- Outlook attachment reminder: https://learn.microsoft.com/en-us/archive/blogs/hub/get-reminded-if-you-forget-an-attachment-before-you-send and https://learn.microsoft.com/answers/a/12274280
- Gmail Smart Compose: https://support.google.com/mail/answer/9116836
- TeachingTip: https://learn.microsoft.com/windows/apps/design/controls/dialogs-and-flyouts/teaching-tip
- InfoBar: https://learn.microsoft.com/windows/apps/design/controls/infobar
- Apple HIG popovers: https://developer.apple.com/design/human-interface-guidelines/popovers
- GNOME HIG popovers: https://developer.gnome.org/hig/patterns/containers/popovers.html ; banners: https://developer.gnome.org/hig/patterns/feedback/banners.html
- WCAG 4.1.3: https://www.w3.org/WAI/WCAG21/Understanding/status-messages ; role=status: https://w3.org/WAI/WCAG22/Techniques/aria/ARIA22
- ARIA combobox pattern: https://w3.org/WAI/ARIA/apg/patterns/combobox
- WinUI notification event: https://learn.microsoft.com/en-us/uwp/api/windows.ui.xaml.automation.peers.automationpeer.raisenotificationevent
- GTK announce: https://docs.gtk.org/gtk4/method.Accessible.announce.html
