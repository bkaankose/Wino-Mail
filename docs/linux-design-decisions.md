# Wino Mail for Linux: design decisions

Decisions for the GTK 4 and libadwaita app in `src/Wino.Mail.Linux` and the Linux control libraries under `controls/` (issue #1216). Shared ViewModels, services, sync, storage and the reader and editor engine are unchanged by any of them; every section below is a presentation decision. The shell, workflow and naming follow the [macOS design decisions](macos-design-decisions.md) and the [Wino design guideline](wino-design-guideline.md) unless a section here says otherwise. Project rules are in [src/Wino.Mail.Linux/AGENTS.md](../src/Wino.Mail.Linux/AGENTS.md); the developer guide is [Linux development](harness/development-linux.md).

## Tiling profile and Omarchy theme (22 November 2026)

The app targets GNOME on Wayland, and the same binary runs on tiling compositors (Hyprland, Sway, Niri, river, i3) and on Omarchy, an Arch and Hyprland desktop that themes the whole system from one palette. On those desktops the compositor owns window placement, size and closing, and GNOME's window chrome looks out of place.

| Topic | Decision |
| --- | --- |
| Detection | `Wino.Platform.Linux` reads only environment variables and state files: `XDG_CURRENT_DESKTOP` (split on `:`) naming Hyprland, sway, niri, river or i3, or `HYPRLAND_INSTANCE_SIGNATURE`, `SWAYSOCK`, `NIRI_SOCKET`, means Tiling; `$XDG_STATE_HOME/omarchy/current/theme` (or `~/.config/omarchy/current/theme`) means Omarchy. No compositor IPC and no D-Bus. |
| Window style setting | Settings › Personalization › Window style: Automatic (the detected style), Standard, Tiling. Stored under the head-local key `LinuxWindowStyle`; the first window reads it from `preferences.json` before the services start. |
| Window buttons | Hidden for every window at once through the GTK setting `gtk-decoration-layout` (`:`) in the Tiling style, and reset to the desktop's value in Standard. No view adds or removes window buttons itself. Windows close through the compositor. `Adw.Dialog` sheets (About, the folder picker, the message source) were expected to lose their close button too; libadwaita 1.10 keeps it in dialogs, and Escape closes them as before. A dialog must never depend on its header close button alone. |
| Flat look | The Tiling style adds one block to the theme stylesheet: window corners and shadows off, 2 to 4 px control and card radii, thin outlines instead of shadows on cards, boxed lists and popovers. Pills (999 px) stay round. It is part of the one theme provider, not a CSS class on windows, so it covers every window, dialog and popover and switches live. |
| Omarchy palette | Applied only when all hold: Omarchy is detected, Follow the Omarchy theme is on (Settings › Personalization, default on, key `LinuxFollowOmarchyTheme`), the Default Wino theme is selected, no theme-editor preview is shown, and the palette's mode (`mode` in `colors.toml`, or `light.mode`) equals the applied light or dark. Otherwise the app looks exactly as without it. An accent picked in Wino wins over the palette's accent. |
| Palette mapping | Window, view and header bar ← `background`; every foreground ← `foreground`; sidebars ← `dark_background`; cards, popovers and dialogs ← `lighter_background` (else 6 % foreground over background); accent ← `accent`; destructive and error ← `red` (else `color1`), success ← `green` (`color2`), warning ← `yellow` (`color3`). `selection` and `muted` are not mapped. The colours replace libadwaita's named colours in both spellings; `ThemeCss` is the only place that redefines them. |
| Live changes | The theme follows Omarchy without a restart: file monitors on Omarchy's `current` folder (the theme folder is replaced on every switch) and on the theme folder itself, settled for 250 ms. Omarchy flips the desktop's colour scheme itself; the app follows it as on GNOME. |
| Window identity | The program name is the application id, so every window, also Settings and the embedded sign-in browser (not added to the application on purpose), reports the Wayland app id `app.winomail.Mail` for compositor rules. |
| Small tiles | Minimum sizes stay as on GNOME (420 × 420 shell, 360 × 400 Settings, 360 × 240 secondary windows). Content must survive a 460 × 490 tile: below 620 sp the Welcome and account setup footers put their links on a line of their own, and rows of action buttons (setup notices, the Wino Intelligence offer, certificate actions) are `Adw.WrapBox`es that wrap instead of widening the page. These breakpoints only trigger below widths that clipped before, so GNOME layouts are unchanged. |
| Out of scope | The reader and composer (the native mail renderer) are not themed from the palette. |

## Keyboard-first navigation (22 November 2026)

The owner asked that shortcuts cover the most used actions and that the UI is easier to navigate with the keyboard. Omarchy and Hyprland users drive everything from the keyboard, and Super with any key belongs to the compositor, so no Wino key uses Super. The same keys stay correct on GNOME.

| Topic | Decision |
| --- | --- |
| One table | Every fixed key is a row of `LinuxKeymap`: registration, the router, the shortcuts overview, tooltips, menu hints and the recorder's conflict check read it. The configurable shortcuts stay in the shared service and Settings. |
| Two kinds of fixed key | Global keys are application accelerators. Keys that depend on the focus (F6, Escape, Alt+Down, Ctrl+J, Ctrl+P, zoom, Ctrl+T, Alt+1 to 5, Ctrl+D, Ctrl+Shift+A) are matched by the window's router after the configurable shortcuts, because accelerators also fire inside dialogs, popovers and entries. A key that does not apply passes on to the focused widget. |
| Window guard | The shell's actions act only while the main window is active, so F9, F5, Ctrl+1 to 4 or Alt+Left in a pop-out or in Settings leave the shell alone. Ctrl+F opens the find bar of the active pop-out; F1 shows the overview over the active window; Ctrl+W closes the active window through its own close request (a visible dialog first). |
| Panes | F6 and Shift+F6 cycle the visible panes: sidebar, content, detail (reader, composer, contact detail, task drawer), trailing panel. The stacked layout offers only the page it shows. While the keyboard moves focus, the pane that holds it gets a thin inner accent line; a click removes it. |
| Escape, Enter, Right | Escape steps from the detail, the trailing panel, an overlay sidebar or the search entry back to the content; a trailing panel that floats over the content closes, and its header button takes the focus. In the list it clears the selection as before. Enter on a list row, and Right on a mail row that is not a collapsed conversation, move into the detail once it shows. Enter on a sidebar row moves to the content. |
| Focus never lost | Removing or hiding the focused widget (a sent composer, the reader between messages) put the focus nowhere or on the split; the shell gives it back to the pane that had it. A page change focuses the new content unless the user is in the sidebar list or the header. |
| Next and previous | Alt+Down and Alt+Up move through messages, contacts, tasks and calendar periods; with the reader focused the focus stays in the reader. |
| Reader | The reader's body counts as text input only for Ctrl+A, Ctrl+C and Ctrl+Insert, so Delete, Ctrl+U and the single keys work while reading. Zoom is per reader window and not stored. |
| Single keys | Gmail-style letters for Mail only, acting with the focus in the message list or the reader, never in an entry, the composer or the sidebar (whose type-ahead keeps the letters). A head-local setting (Settings › Keyboard shortcuts), on by default with the Tiling window style and off elsewhere; the user's choice wins. No chords. |
| Forward | Seeded once as the configurable Mail shortcut Ctrl+L, so Settings and the menu hints show it; Reset to defaults seeds it again. |
| Shift+Delete | Runs the mode's Delete shortcut with Shift held; the request coordinator makes it a permanent delete after its confirmation. |
| Dialogs | Alert responses and form dialog buttons get unique Alt+letter mnemonics; Escape and the default response were already right. |
| Left out | A command palette, Go to Inbox, save and discard draft keys, a contact edit key, next and previous in pop-outs. |

| Key | Action | Where |
| --- | --- | --- |
| F6, Shift+F6 | Next and previous pane | Main window, all modes, also from text fields |
| F9 | Show or hide the sidebar and focus it, or the content | Main window |
| Escape | Back to the list (detail, trailing panel, overlay sidebar, search); close a floating trailing panel; clear the selection in the list | Main window |
| Enter, Right | Open the selected item into the reader, composer, contact detail or task drawer | Lists |
| Alt+Down, Alt+Up | Next and previous message, contact, task or calendar period | Main window |
| Alt+Left | Back | Main window |
| Ctrl+1 to Ctrl+4 | Mail, Calendar, People, To Do | Main window |
| F5 | Synchronize | Main window |
| Ctrl+F | Search, or find in the active pop-out | Main window and pop-outs |
| F1, Ctrl+? | Keyboard shortcuts overview | Main window and pop-outs |
| Ctrl+comma | Settings | Main window and pop-outs |
| Ctrl+W | Close the active window (its dialog first) | Main window and pop-outs |
| Ctrl+Q | Quit | Main window and pop-outs |
| Ctrl+N, Ctrl+R, Ctrl+Shift+R, Ctrl+L | New mail, reply, reply all, forward (configurable) | Mail |
| Ctrl+U, Ctrl+Shift+G, Ctrl+Shift+A, Ctrl+Shift+V, Ctrl+Shift+T | Read or unread, flag, archive, move, create task (configurable) | Mail |
| Delete, Shift+Delete | Delete, delete permanently | Mail |
| Ctrl+Enter | Send (configurable) | Composer |
| Ctrl+J | Junk or not junk | Mail list and reader |
| Ctrl+O | Pop out the reader or the docked composer | Mail |
| Ctrl+P | Print the message | Reader, also popped out |
| Ctrl+plus or Ctrl+equal, Ctrl+minus, Ctrl+0 | Zoom in, zoom out, reset zoom | Reader, also popped out |
| Ctrl+Shift+A | Attach files | Focus in the composer, also popped out |
| Ctrl+T | Today | Calendar |
| Alt+1 to Alt+5 | Day, Week, Work week, Month, Year | Calendar |
| Ctrl+D | Complete the selected tasks | To Do |
| Ctrl+Alt+P, Ctrl+Alt+A | Ask Wino Assistant by voice, by typing (a second press sends or closes the bubble) | Every Wino window while Wino Assistant runs |
| j, k | Next and previous message | Mail, single keys on |
| r, a, f | Reply, reply all, forward | Mail, single keys on |
| e, #, u, s, v | Archive, delete, read or unread, flag, move | Mail, single keys on |
| /, ? | Search, shortcuts overview | Mail, single keys on |

The Settings window is not an application window: it keeps its own Ctrl+W and Escape, and the application keys do not reach it. The overview also lists keys GTK widgets handle themselves: Ctrl+A and Ctrl+Z in the list, Left and Right on conversations and calendar periods, Menu and Shift+F10, F10, and Ctrl+B, Ctrl+I, Ctrl+U, Ctrl+K, Ctrl+F and Ctrl+H in the composer.

## Wino Assistant (6 December 2026)

- **Own window.** The bubble is a small undecorated, non-resizable top-level window with a transparent background (`LinuxVoiceBubbleHost`), sized by the bubble's content and transient for the main window while it is shown. It is not a popover or an overlay of the main window, because the assistant opens while Wino is in the background. The window belongs to the application, so it carries the app id `app.winomail.Mail`; tiling compositors float it as a fixed-size transient window.
- **No position.** Wayland lets no client place a window, so the compositor decides where the bubble opens and Settings has no "Bubble position" row.
- **Portal-owned keys.** The system-wide shortcuts go through `org.freedesktop.portal.GlobalShortcuts`: Wino proposes Ctrl+Alt+P (voice) and Ctrl+Alt+A (typing) once, and the desktop owns the keys from then on. There is no shortcut recorder; Settings shows the desktop's description of the keys, a switch per shortcut (an activation of a switched-off shortcut is dropped) and "Change in system settings" when the portal can open them. The keys differ from Windows and macOS (Ctrl+Alt+T opens a terminal on GNOME and Ubuntu).
- **In-app fallback.** The same two keys are fixed application keys (`LinuxKeymap`), so they work while a Wino window has the focus on a desktop without the portal; Settings then says so. They act in every Wino window, the bubble included, and only while Wino Assistant runs and voice control is on.
- **Tiling look.** Under the Tiling style the bubble drops its soft shadow for a 1 px outline, like popovers.

## Find a time in the event editor (25 December 2026)

- **One card in the form.** The scheduling assistant opens as a card without a title under the time fields: the week row, the suggested times, then the timeline. The card is a direct child of the form's column and not of the glyph row beside it, because a horizontal GTK box takes the card's height at its smallest width as its own minimum.
- **Four or two in a row.** The suggested times stand four in a row when each gets 140 px, otherwise two by two. Below 440 px the week arrows shrink from 52 to 44 px and the gaps from 8 to 4 px. The date rows wrap in a narrow window.
- **The timeline is one widget.** `WinoSchedulingTimeline` draws all rows and the chosen time on one focusable surface with the slider role; its value is the chosen time in words. A click moves the event when the button is released, so a touch drag scrolls the form. Left and Right move it in steps.
- **The chosen time uses the fill colour.** The band takes `@accent_bg_color`, not `@accent_color`: the text shade of an orange or red accent looks like the red of a conflict.

## Requests of AI apps (27 December 2026)

- **Own window, no parent.** The MCP Server's approval window is a normal window with a header bar, not transient for the main window, so it opens while the main window is hidden. It is not registered with `WindowManager`, because the app lock hides those windows, and it does not join the application, so the app's accelerators do not run in it.
- **The compositor decides about place and focus.** The window is shown without asking for the focus. When it is not active after 0.8 seconds, a desktop notification with the same title opens it (`app.mcp-approval`, which the app lock leaves enabled).
- **No default button.** The first focus rests on the title. A Return or Space typed for another app answers nothing. The PIN field takes the focus only once an answer counts.
- **Refusal first.** The two answers stand side by side with the refusal at the start and the suggested button at the end, and "Edit in Wino" is a flat button below. "Attach file" is the action of the warning it answers. The close button refuses.
- **Fixed width.** The window is 452 px wide and as tall as its content; the part above the warnings scrolls when the screen is low.

## Search field and Smart Search (29 December 2026)

- **One field everywhere.** `WinoSearchField` is 32 px high with 16 px corners, at most 420 px wide, with the search button at the end. The header uses it in every mode and the Settings window uses it above its page list. Only mail shows the round Local, Online and Smart pills and the filter button. The entry inside stays a `Gtk.SearchEntry`, so its clear button, its keys and its delay are GTK's own.
- **Narrow windows.** Below Wide the filter button and the account line under the title go away; "Search filters…" stays in the list's filter menu. In Compact the search button and the title go away too, because the pills need the room and the list header names the folder. The pills never hide.
- **Pills.** They are radio buttons with one tab stop; the arrow keys move the choice. A click keeps the caret in the text. Local and Online repeat the search on screen, Smart waits for Enter or the search button.
- **Purple is fixed.** Smart uses the same purple as Windows and not the desktop accent, in one pair per scheme (`WinoStyle.Smart`). High contrast uses the accent and no motion.
- **Drawn outline.** GTK CSS cannot draw a border step by step, so the control draws the outline over the field: once around when Smart is selected, and a light while a question runs. Its frame callback lives only during these two, and "enable animations" switched off removes both.
- **Tags.** Filters and the words Advanced Search understood are tags of 24 px with 4 px corners, a subtle fill and an X. The bar shows only what is in use; the switches for unread, attachments and flagged are in the search filters.
- **No bar for a question.** The scope bar hides for Smart: a question covers the whole mailbox, and the card above the list says what happened. The clear button or Escape goes back to the folder.
- **Reasons always show.** The reason takes the place of the preview text, also when the preview line is off. Compact rows become Medium rows while they carry a reason.
