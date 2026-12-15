// The only browser-side code for exports (F-17, F-46, F-81): hand a file to the browser as a download, and put plain text and
// styled HTML on the clipboard. Everything else (building the files, deciding what to offer) is C#, in Services/FileDelivery.cs.
// Loaded on demand as a module; if it can't load, only exporting stops working.

/** Saves the bytes of a .NET stream as a file download. */
export async function downloadStream(fileName, contentType, streamReference) {
    const blob = new Blob([await streamReference.arrayBuffer()], { type: contentType });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = fileName;
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 10000);
}

/** Copies plain text and, if given, styled HTML so a word processor pastes the styling. Returns false if the browser refuses (it needs HTTPS and a click). */
export async function copyRich(plainText, html) {
    try {
        const items = { 'text/plain': new Blob([plainText], { type: 'text/plain' }) };
        if (html) {
            items['text/html'] = new Blob([html], { type: 'text/html' });
        }

        await navigator.clipboard.write([new ClipboardItem(items)]);
        return true;
    } catch {
        return false;
    }
}
