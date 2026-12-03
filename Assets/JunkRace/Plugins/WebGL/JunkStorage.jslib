// Запасное хранилище для веб-версии: localStorage живёт на сайте (origin) и переживает
// обновление билда, даже если IndexedDB (там Unity держит PlayerPrefs) недоступна или сбрасывается.
mergeInto(LibraryManager.library, {
    JunkStorageSet: function (key, value) {
        try { localStorage.setItem("junkrace." + UTF8ToString(key), UTF8ToString(value)); return 1; }
        catch (e) { return 0; }
    },
    JunkStorageRemove: function (key) {
        try { localStorage.removeItem("junkrace." + UTF8ToString(key)); return 1; }
        catch (e) { return 0; }
    },
    JunkStorageGet: function (key) {
        var v = null;
        try { v = localStorage.getItem("junkrace." + UTF8ToString(key)); } catch (e) { }
        if (v === null) return 0;
        return stringToNewUTF8(v);
    },
    // Ключи с префиксом (например open-worlds.): нужно, чтобы восстановить сохранения
    // мира после того, как браузер снёс IndexedDB.
    JunkStorageList: function (prefix) {
        var p = "junkrace." + UTF8ToString(prefix);
        var out = [];
        try {
            for (var i = 0; i < localStorage.length; i++) {
                var k = localStorage.key(i);
                if (k && k.indexOf(p) === 0) out.push(k.substring(p.length));
            }
        } catch (e) { }
        return stringToNewUTF8(out.join("\n"));
    }
});
