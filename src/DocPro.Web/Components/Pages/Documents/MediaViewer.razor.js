// Dragging a zoomed scan around. Done here rather than on the server: a pointermove fires dozens
// of times a second, and a round trip to C# for each one would make the page trail the mouse.
//
// The offset goes on .viewer-pan, the wrapper around the <img>, never on the image itself: the
// image's style attribute is rendered by Blazor (zoom and rotation), and every re-render would
// overwrite a translate written into it. Blazor renders no style on the wrapper, so it leaves
// this one alone. And because the translate sits outside the rotation, the page follows the
// mouse in screen directions whichever way it has been turned.

const offsets = new WeakMap();

function apply(pan, offset) {
    pan.style.transform = offset.x === 0 && offset.y === 0 ? '' : `translate(${offset.x}px, ${offset.y}px)`;
}

// Listens on the canvas, which stays for the whole life of the viewer, and looks the wrapper up
// on every press: the wrapper is replaced when the page changes or a PDF takes its place.
export function attachPan(canvas) {
    const onPointerDown = (event) => {
        if (event.button !== 0) {
            return;
        }

        const pan = canvas.querySelector('.viewer-pan');
        // Only while zoomed in: at fit size there is nothing outside the frame to drag into view.
        if (!pan || !pan.classList.contains('viewer-pan-enabled') || !pan.contains(event.target)) {
            return;
        }

        // Otherwise the browser starts its own drag of the image file, or selects text.
        event.preventDefault();

        const offset = offsets.get(pan) ?? { x: 0, y: 0 };
        offsets.set(pan, offset);
        const startX = event.clientX - offset.x;
        const startY = event.clientY - offset.y;

        // Captured, so the drag carries on when the pointer leaves the canvas mid-move and still
        // ends when the button is let go outside it.
        pan.setPointerCapture(event.pointerId);
        pan.classList.add('viewer-pan-dragging');

        const onMove = (moveEvent) => {
            offset.x = moveEvent.clientX - startX;
            offset.y = moveEvent.clientY - startY;
            apply(pan, offset);
        };
        const onEnd = () => {
            pan.removeEventListener('pointermove', onMove);
            pan.removeEventListener('pointerup', onEnd);
            pan.removeEventListener('pointercancel', onEnd);
            pan.classList.remove('viewer-pan-dragging');
        };

        pan.addEventListener('pointermove', onMove);
        pan.addEventListener('pointerup', onEnd);
        pan.addEventListener('pointercancel', onEnd);
    };

    canvas.addEventListener('pointerdown', onPointerDown);

    return {
        dispose: () => canvas.removeEventListener('pointerdown', onPointerDown),
    };
}

// Back to the centre — Fit, another page, or zooming out to fit size.
export function resetPan(canvas) {
    const pan = canvas.querySelector('.viewer-pan');
    if (pan) {
        offsets.delete(pan);
        apply(pan, { x: 0, y: 0 });
    }
}
