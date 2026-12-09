let handler = null;

// The one action handled here instead of on the server, because focusing a box needs no state:
// a round trip to C# and back would only add latency to a caret move. The string is the same
// ShortcutCatalog.FocusTitle key the server sends down — the two have to stay in step.
const FOCUS_TITLE = 'FocusTitle';

// The bindings come from the server (IShortcutService) rather than being written here, so
// /admin/shortcuts is the only place a keystroke is decided.
//
// Matching is on event.code — the physical key — never event.key. event.key reports the character
// the active layout produces, so a binding written against the S key stops matching the moment a
// cataloguer switches to Greek and that key starts reporting "σ".
export function registerKeyboardShortcuts(dotNetRef, bindings) {
    handler = (event) => {
        // Holding a key down should fire a save once, not once per repeat.
        if (event.repeat) {
            return;
        }

        // Cmd and Ctrl are the same shortcut as far as this screen is concerned, as before.
        const ctrl = event.ctrlKey || event.metaKey;

        const match = bindings.find(binding =>
            binding.code &&
            binding.code === event.code &&
            binding.ctrl === ctrl &&
            binding.alt === event.altKey &&
            binding.shift === event.shiftKey);

        if (!match) {
            return;
        }

        event.preventDefault();

        if (match.action === FOCUS_TITLE) {
            focusTitleField();
            return;
        }

        commitFocusedEditor();
        dotNetRef.invokeMethodAsync('OnShortcut', match.action);
    };

    document.addEventListener('keydown', handler);
}

export function unregisterKeyboardShortcuts() {
    if (handler) {
        document.removeEventListener('keydown', handler);
        handler = null;
    }
}

// Swaps the address bar entry without routing. NavigationManager.NavigateTo can't do this: the
// router is static SSR (Routes.razor has no render mode), so it would re-fetch the page from the
// server and tear down the component that is still mid-operation.
export function replaceUrl(url) {
    history.replaceState(null, '', url);
}

// Brings a field into view and puts the caret in it, for the validation icon. A plain "#id" link
// would be a router navigation here, not a scroll — see replaceUrl above for why the router is off
// limits on this page. preventScroll keeps the focus from undoing the smooth scroll that just ran.
export function scrollToField(id) {
    const field = document.getElementById(id);
    if (!field) {
        return;
    }

    field.scrollIntoView({ behavior: 'smooth', block: 'center' });

    const editor = field.querySelector('input:not([type=hidden]), textarea, select');
    if (editor) {
        editor.focus({ preventScroll: true });
    }
}

// The form's text boxes hand their value to the server when they lose focus, not on every
// keystroke — so a shortcut pressed with the caret still in one used to save the record without
// what had just been typed there (the stress test's phase 0 caught Ctrl+S saving an empty title).
// Blurring raises the editor's change event before the shortcut's own call goes out, and both
// travel the same circuit in order, so the value lands first. The caret goes straight back.
function commitFocusedEditor() {
    const active = document.activeElement;
    if (active instanceof HTMLInputElement || active instanceof HTMLTextAreaElement) {
        active.blur();
        active.focus({ preventScroll: true });
    }
}

function focusTitleField() {
    const input = document.querySelector('#entry-title-field input');
    if (input) {
        input.focus();
    }
}
