window.agent24 = {
    scrollToBottom: function (id) {
        var el = document.getElementById(id);
        if (el) { el.scrollIntoView({ block: "end" }); }
    }
};
