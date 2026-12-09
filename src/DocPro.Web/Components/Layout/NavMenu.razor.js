// Makes the header's <details> dropdowns behave like menus. They already open, close and take
// keyboard focus with no script at all (name="app-nav" keeps just one open at a time); this adds
// what <details> cannot do itself: close on a click elsewhere, on Escape, and once a link in the
// panel has navigated — enhanced navigation keeps the header's DOM, so an open panel stayed open
// over the new page. Listeners sit on document, so they survive the header being re-rendered.

function closeAll(except) {
    for (const group of document.querySelectorAll(".app-nav-group[open]")) {
        if (group !== except) {
            group.open = false;
        }
    }
}

document.addEventListener("click", event => {
    const group = event.target.closest(".app-nav-group");
    closeAll(group);
    if (group && event.target.closest(".app-nav-dropdown a")) {
        group.open = false;
    }
});

document.addEventListener("keydown", event => {
    if (event.key !== "Escape") {
        return;
    }

    const open = document.querySelector(".app-nav-group[open]");
    if (open) {
        open.open = false;
        open.querySelector("summary")?.focus();
    }
});

window.Blazor?.addEventListener("enhancedload", () => closeAll(null));
