/*
 * Pages d'authentification : amélioration progressive (ADR-009).
 * Tout fonctionne sans ce script ; il ajoute seulement :
 *   - la bascule œil du mot de passe ([data-auth-toggle-password]) ;
 *   - l'état « en cours » du bouton d'envoi ([data-auth-submit]) et le blocage du double envoi.
 * Délégation d'événements sur document : reste valable après une navigation améliorée de Blazor,
 * qui remplace le contenu de la page sans recharger ce script. Aucun texte ici : les libellés
 * viennent des attributs data-* posés par les composants (AuthMessages).
 */
(function () {
    "use strict";

    function closest(target, selector) {
        return target && target.closest ? target.closest(selector) : null;
    }

    document.addEventListener("click", function (event) {
        var toggle = closest(event.target, "[data-auth-toggle-password]");
        if (!toggle) { return; }

        var input = document.getElementById(toggle.getAttribute("aria-controls"));
        if (!input) { return; }

        var reveal = input.type === "password";
        input.type = reveal ? "text" : "password";
        toggle.setAttribute("aria-pressed", reveal ? "true" : "false");

        var label = toggle.getAttribute(reveal ? "data-label-hide" : "data-label-show");
        if (label) { toggle.setAttribute("aria-label", label); }
    });

    function setBusy(form, button) {
        var label = button.querySelector(".auth-btn__label");
        var busyLabel = button.getAttribute("data-busy-label");

        form.setAttribute("data-auth-busy", "true");
        button.setAttribute("aria-disabled", "true"); // pas « disabled » : le focus reste sur le bouton
        button.classList.add("is-busy");

        if (label && busyLabel) {
            button.setAttribute("data-auth-label", label.textContent);
            label.textContent = busyLabel;
        }
    }

    function reset(form) {
        var button = form.querySelector("[data-auth-submit]");
        form.removeAttribute("data-auth-busy");
        if (!button) { return; }

        var label = button.querySelector(".auth-btn__label");
        var original = button.getAttribute("data-auth-label");
        button.removeAttribute("aria-disabled");
        button.classList.remove("is-busy");

        if (label && original !== null) {
            label.textContent = original;
            button.removeAttribute("data-auth-label");
        }
    }

    document.addEventListener("submit", function (event) {
        var form = event.target;
        if (!form || !form.querySelector) { return; }

        var button = form.querySelector("[data-auth-submit]");
        if (!button) { return; }

        if (form.getAttribute("data-auth-busy") === "true") {
            event.preventDefault(); // envoi déjà en cours
            return;
        }

        // Après les autres écouteurs : si l'un d'eux annule l'envoi, on ne passe pas en « en cours ».
        window.setTimeout(function () {
            if (!event.defaultPrevented) { setBusy(form, button); }
        }, 0);
    });

    // Retour arrière (cache de navigation) : ne pas restaurer un bouton figé en « en cours ».
    window.addEventListener("pageshow", function (event) {
        if (!event.persisted) { return; }
        var forms = document.querySelectorAll("form[data-auth-busy]");
        for (var i = 0; i < forms.length; i++) { reset(forms[i]); }
    });
})();
