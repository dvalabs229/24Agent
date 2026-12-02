/*
 * Pages d'authentification : amélioration progressive (ADR-009).
 * Tout fonctionne sans ce script ; il ajoute seulement :
 *   - la bascule œil du mot de passe ([data-auth-toggle-password]) ;
 *   - le focus sur le premier message d'erreur après une navigation améliorée (HTML natif : autofocus) ;
 *   - l'état « en cours » du bouton d'envoi ([data-auth-submit]) et le blocage du double envoi.
 *   - la jauge de force du mot de passe pendant la saisie ([data-auth-strength], composant StrengthMeter).
 *   - le code d'activation à 6 chiffres : saisie guidée, collage, case en cours ([data-otp-input], composant OtpInput) ;
 *   - le décompte du renvoi du code ou de l'e-mail ([data-retry-at], écrans /activate et /forgot-password/sent).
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
        toggle.setAttribute("aria-pressed", reveal ? "true" : "false"); // libellé fixe : seul l'état change
    });

    function setBusy(form, button) {
        var label = button.querySelector(".auth-btn__label");
        var busyLabel = button.getAttribute("data-busy-label");

        form.setAttribute("data-auth-busy", "true");
        button.setAttribute("aria-disabled", "true"); // pas « disabled » : le focus reste sur le bouton
        button.setAttribute("aria-busy", "true");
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
        button.removeAttribute("aria-busy");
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

    /*
     * Jauge de force du mot de passe.
     * Reproduit PasswordRules + PasswordStrength (DvaLabs.Agent24.Application/Auth), que le serveur utilise pour le rendu
     * initial : toute modification de l'un doit être répercutée dans l'autre (tests : PasswordStrengthTests).
     *
     *   Accepté si : non blanc, 8 à 128 caractères, au moins une lettre, un chiffre (0-9) et un caractère qui n'est ni lettre ni chiffre.
     *   Refusé (ou vide de sens) -> niveau 0 « faible ». Accepté -> un point par critère :
     *     12 caractères ou plus ; 16 ou plus ; majuscule ET minuscule ; au moins 10 caractères différents.
     *   0-1 point -> niveau 1 « moyen » ; 2 -> 2 « bon » ; 3-4 -> 3 « excellent ».
     *   Motif prévisible (moins de la moitié de caractères distincts, 4 identiques d'affilée, suite de 4 : abcd, 4321)
     *   -> plafonné à « moyen ».
     *   Barres allumées = niveau + 1 ; champ vide = aucune barre et rappel des règles (data-label-empty).
     *
     * Écart assumé : la liste des mots de passe courants reste côté serveur (« Password1! » : « moyen » ici, refusé à l'envoi).
     * Les caractères sont examinés un par un, en unités UTF-16 comme en C# (char), pour obtenir les mêmes résultats.
     * Les textes viennent des data-label-* du composant : aucun texte ici.
     */
    var reLetter = null, reLetterOrDigit = null, reUpper = null, reLower = null;
    try {
        reLetter = /^\p{L}$/u;
        reLetterOrDigit = /^[\p{L}\p{Nd}]$/u;
        reUpper = /^\p{Lu}$/u;
        reLower = /^\p{Ll}$/u;
    } catch (e) {
        reLetter = null; // navigateur trop ancien pour \p{…} : la jauge reste celle du serveur
    }

    function anyUnit(value, test) {
        for (var i = 0; i < value.length; i++) {
            if (test(value.charAt(i))) { return true; }
        }
        return false;
    }

    function isAccepted(value) {
        if (value.replace(/\s/g, "") === "" || value.length < 8 || value.length > 128) { return false; }
        return anyUnit(value, function (c) { return reLetter.test(c); })
            && anyUnit(value, function (c) { return c >= "0" && c <= "9"; })
            && anyUnit(value, function (c) { return !reLetterOrDigit.test(c); });
    }

    function lowerUnit(c) {
        var lower = c.toLowerCase();
        return lower.length === 1 ? lower : c; // ex. « İ » se décompose en deux unités : on garde l'original
    }

    function isPredictable(value, distinct) {
        if (distinct * 2 < value.length) { return true; }

        var run = 1, up = 1, down = 1;
        for (var i = 1; i < value.length; i++) {
            var previous = lowerUnit(value.charAt(i - 1)).charCodeAt(0);
            var current = lowerUnit(value.charAt(i)).charCodeAt(0);
            run = current === previous ? run + 1 : 1;
            up = current === previous + 1 ? up + 1 : 1;
            down = current === previous - 1 ? down + 1 : 1;
            if (run >= 4 || up >= 4 || down >= 4) { return true; }
        }
        return false;
    }

    /** -1 : champ vide ; 0 à 3 : faible, moyen, bon, excellent (PasswordStrengthLevel). */
    function strengthLevel(value) {
        if (!value) { return -1; }
        if (!reLetter || !isAccepted(value)) { return 0; }

        var distinct = Object.keys(value.split("").reduce(function (seen, c) { seen[c] = true; return seen; }, {})).length;
        var points = 0;
        if (value.length >= 12) { points++; }
        if (value.length >= 16) { points++; }
        if (anyUnit(value, function (c) { return reUpper.test(c); }) && anyUnit(value, function (c) { return reLower.test(c); })) { points++; }
        if (distinct >= 10) { points++; }

        var level = points <= 1 ? 1 : (points === 2 ? 2 : 3);
        return isPredictable(value, distinct) && level > 1 ? 1 : level;
    }

    function updateStrength(meter, input) {
        var level = strengthLevel(input.value);
        var bars = meter.querySelectorAll(".auth-strength__bar");
        for (var i = 0; i < bars.length; i++) {
            bars[i].classList.toggle("is-on", i <= level);
        }

        var label = meter.querySelector("[data-auth-strength-label]");
        var text = meter.getAttribute(level < 0 ? "data-label-empty" : "data-label-" + level);
        if (label && text !== null && label.textContent !== text) { label.textContent = text; }
    }

    function meterFor(input) {
        var meters = document.querySelectorAll("[data-auth-strength]");
        for (var i = 0; i < meters.length; i++) {
            if (meters[i].getAttribute("data-auth-strength") === input.id) { return meters[i]; }
        }
        return null;
    }

    document.addEventListener("input", function (event) {
        var input = event.target;
        if (!input || !input.id || input.tagName !== "INPUT") { return; }

        var meter = meterFor(input);
        if (meter) { updateStrength(meter, input); }
    });

    // Retour arrière (cache de navigation) : le navigateur restaure la saisie sans événement « input ».
    // Pas de synchronisation au chargement : le rendu serveur est déjà juste (y compris la liste des mots de passe courants).
    window.addEventListener("pageshow", function (event) {
        if (!event.persisted) { return; }
        var meters = document.querySelectorAll("[data-auth-strength]");
        for (var i = 0; i < meters.length; i++) {
            var input = document.getElementById(meters[i].getAttribute("data-auth-strength"));
            if (input) { updateStrength(meters[i], input); }
        }
    });

    /*
     * Code d'activation (composant OtpInput) : amélioration progressive d'UN seul <input data-otp-input>.
     *   - saisie guidée : seuls les chiffres passent (touches et saisie), jamais plus que la longueur des cases ;
     *   - collage : « 123 456 » ou « Code : 123456 » donne 123456 ;
     *   - case en cours : data-otp-ready sur l'enveloppe, puis .is-active sur la case qui suit le dernier chiffre saisi
     *     (la dernière case quand les six sont saisis). Le CSS ne la montre que tant que le champ a le focus.
     * Pas d'envoi automatique à six chiffres : une faute de frappe consommerait un des 5 essais.
     * Même règle que le serveur (CodeHasher.TryNormalize) : chiffres ASCII uniquement, espaces ignorés.
     */
    function otpMax(input) {
        var max = parseInt(input.getAttribute("maxlength"), 10);
        return isNaN(max) || max < 1 ? 6 : max;
    }

    function otpDigits(text, max) {
        return String(text).replace(/\D/g, "").slice(0, max);
    }

    function syncOtp(input) {
        var otp = closest(input, "[data-auth-otp]");
        if (!otp) { return; }

        var cells = otp.querySelectorAll(".auth-otp__cell");
        var active = Math.min(input.value.length, cells.length - 1);
        otp.setAttribute("data-otp-ready", "");
        for (var i = 0; i < cells.length; i++) {
            cells[i].classList.toggle("is-active", i === active);
        }
    }

    function syncAllOtp() {
        var inputs = document.querySelectorAll("[data-otp-input]");
        for (var i = 0; i < inputs.length; i++) { syncOtp(inputs[i]); }
    }

    document.addEventListener("keydown", function (event) {
        var input = event.target;
        if (!input || !input.hasAttribute || !input.hasAttribute("data-otp-input")) { return; }
        if (event.ctrlKey || event.metaKey || event.altKey) { return; }

        // Un caractère imprimable qui n'est pas un chiffre : refusé tout de suite (Entrée, Retour arrière, flèches : key.length > 1).
        if (event.key && event.key.length === 1 && !/\d/.test(event.key)) { event.preventDefault(); }
    });

    document.addEventListener("input", function (event) {
        var input = event.target;
        if (!input || !input.hasAttribute || !input.hasAttribute("data-otp-input")) { return; }

        // Filet pour les claviers virtuels et la saisie automatique, qui n'envoient pas toujours des touches.
        var clean = otpDigits(input.value, otpMax(input));
        if (clean !== input.value) { input.value = clean; }
        syncOtp(input);
    });

    document.addEventListener("paste", function (event) {
        var input = event.target;
        if (!input || !input.hasAttribute || !input.hasAttribute("data-otp-input")) { return; }

        var data = event.clipboardData || window.clipboardData;
        if (!data) { return; } // pas d'accès au presse-papiers : le comportement du navigateur reste valable
        var pasted = otpDigits(data.getData("text"), otpMax(input));
        event.preventDefault();
        if (!pasted) { return; }

        // Remplace la sélection (tout, si l'on a sélectionné le champ), sans dépasser la longueur du code.
        var start = input.selectionStart === null ? input.value.length : input.selectionStart;
        var end = input.selectionEnd === null ? start : input.selectionEnd;
        var next = otpDigits(input.value.slice(0, start) + pasted + input.value.slice(end), otpMax(input));
        input.value = next;
        var caret = Math.min(start + pasted.length, next.length);
        input.setSelectionRange(caret, caret);
        syncOtp(input);
    });

    /*
     * Renvoi du code : décompte « Renvoyer le code (0:42) ». Le SERVEUR impose les 60 secondes (il répond « patientez » si l'on
     * clique trop tôt) : ici, de l'affichage seulement.
     *   data-retry-at   : instant (ISO 8601, UTC) où le renvoi redevient possible ;
     *   data-server-now : heure du serveur à l'envoi de la page. L'écart avec l'horloge du navigateur est mesuré une fois
     *                     (data-auth-skew) et corrigé : un téléphone mal réglé n'allonge ni ne raccourcit le décompte.
     * Format « m:ss », arrondi à la seconde SUPÉRIEURE, comme ActivationCountdown.Format (Application/Auth).
     * Un seul minuteur pour la page, qui cherche les éléments à chaque passage : il reste valable après une navigation
     * améliorée de Blazor. Aucune requête réseau : rien à limiter côté serveur.
     */
    function formatCountdown(seconds) {
        var s = Math.max(0, seconds);
        return Math.floor(s / 60) + ":" + (s % 60 < 10 ? "0" : "") + (s % 60);
    }

    function skewOf(node) {
        var known = node.getAttribute("data-auth-skew");
        if (known !== null) { return parseFloat(known) || 0; }

        var serverNow = Date.parse(node.getAttribute("data-server-now") || "");
        var skew = isNaN(serverNow) ? 0 : serverNow - Date.now();
        node.setAttribute("data-auth-skew", String(skew));
        return skew;
    }

    function tickCountdowns() {
        if (document.hidden) { return; }

        var nodes = document.querySelectorAll("[data-retry-at]");
        for (var i = 0; i < nodes.length; i++) {
            var node = nodes[i];
            var retryAt = Date.parse(node.getAttribute("data-retry-at"));
            if (isNaN(retryAt)) { continue; }

            var remaining = Math.ceil((retryAt - (Date.now() + skewOf(node))) / 1000);
            var timer = node.querySelector("[data-auth-timer]");
            if (remaining > 0) {
                node.setAttribute("aria-disabled", "true"); // pas « disabled » : le focus reste sur le bouton
                if (timer) { timer.textContent = " (" + formatCountdown(remaining) + ")"; }
            } else {
                node.removeAttribute("aria-disabled");
                if (timer) { timer.textContent = ""; }
            }
        }
    }

    // Délai non écoulé : le clic (ou Entrée) n'envoie rien.
    document.addEventListener("click", function (event) {
        var button = closest(event.target, "[data-auth-resend][aria-disabled=\"true\"]");
        if (button) { event.preventDefault(); }
    });

    window.setInterval(tickCountdowns, 1000);
    tickCountdowns();
    syncAllOtp();

    /*
     * Après une navigation améliorée, le DOM est remplacé : le navigateur ne rejoue pas « autofocus » et Blazor place le focus
     * sur le titre. On le donne au premier élément marqué autofocus (message d'erreur, champ en faute, saisie du code),
     * sauf si la personne est déjà dans un champ. Au chargement complet, l'attribut natif suffit.
     */
    function focusFirstTarget() {
        var active = document.activeElement;
        if (active && active !== document.body && /^(INPUT|TEXTAREA|BUTTON|A)$/.test(active.tagName)) { return; }

        var target = document.querySelector(".auth-layout main [autofocus]");
        if (target && typeof target.focus === "function") { target.focus(); }
    }

    // Navigation améliorée de Blazor et retour arrière (cache de navigation) : le contenu est remplacé ou restauré sans rechargement.
    if (window.Blazor && typeof window.Blazor.addEventListener === "function") {
        window.Blazor.addEventListener("enhancedload", function () {
            tickCountdowns();
            syncAllOtp();
            window.setTimeout(focusFirstTarget, 0); // après le focus que Blazor pose lui-même sur le titre
        });
    }
    window.addEventListener("pageshow", function () { tickCountdowns(); syncAllOtp(); });
})();
