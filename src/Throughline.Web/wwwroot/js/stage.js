// Small browser helpers: the draft kept in this browser and text measuring.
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

    // Widest of the given texts in the given CSS font, in pixels (after web fonts have loaded).
    async textWidth(texts, font) {
        await document.fonts.ready;
        const ctx = (this._canvas ??= document.createElement("canvas")).getContext("2d");
        ctx.font = font;
        return Math.max(0, ...texts.map(t => ctx.measureText(t).width));
    }
};
