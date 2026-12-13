// Small browser helpers: the draft kept in this browser, reading and saving files, text measuring.
window.throughline = {
    // The document being edited lives only in this browser until it is saved elsewhere.
    loadDraft() {
        try {
            const text = localStorage.getItem("throughline.draft");
            return text ? { text, name: localStorage.getItem("throughline.draftName") || "" } : null;
        } catch { return null; }
    },

    saveDraft(text, name) {
        try {
            localStorage.setItem("throughline.draft", text);
            localStorage.setItem("throughline.draftName", name || "");
        } catch { }
    },

    // The chosen files of an <input type=file>: a folder keeps the path of every file inside it.
    async readFiles(input) {
        const files = Array.from(input.files || []);
        const read = await Promise.all(files.map(async f => ({ path: f.webkitRelativePath || f.name, text: await f.text() })));
        input.value = "";
        return read;
    },

    // Offers bytes (base64) to the user as a file.
    download(name, base64, type) {
        const bytes = Uint8Array.from(atob(base64), c => c.charCodeAt(0));
        const url = URL.createObjectURL(new Blob([bytes], { type }));
        const a = Object.assign(document.createElement("a"), { href: url, download: name });
        document.body.append(a);
        a.click();
        a.remove();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    },

    // Widest of the given texts in the given CSS font, in pixels (after web fonts have loaded).
    async textWidth(texts, font) {
        await document.fonts.ready;
        const ctx = (this._canvas ??= document.createElement("canvas")).getContext("2d");
        ctx.font = font;
        return Math.max(0, ...texts.map(t => ctx.measureText(t).width));
    }
};
