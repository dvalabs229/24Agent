# 05 — Refonte du module Authentification

> Statut : **A1 à A5 livrées** (A5.2 : finition, accessibilité, documentation) ; A0 et A6 restent hors du code livré. Décisions : ADR-002 (amendée), ADR-015, ADR-016.
> Maquettes : `24Agent Console maquettes` (logo, connexion, création de compte, activation, mot de passe oublié, lien envoyé, nouveau mot de passe, mot de passe modifié, lien expiré). L'écran « adresse inconnue » est **supprimé** (fuite d'existence des comptes).

## Écarts maquettes ↔ existant (à ne pas perdre de vue)

| Sujet | Maquette | Existant / décision |
|---|---|---|
| Inscription | Nom complet, e-mail, mot de passe, CGU | Ajout du champ **Nom de l'entreprise** (maquette à mettre à jour) ; plus de confirmation du mot de passe |
| Activation | Code à 6 chiffres, renvoi (0:42), modifier l'e-mail | Pas d'activation aujourd'hui : table `AuthCodes`, `RequireConfirmedAccount = true` |
| Mot de passe oublié | Message d'erreur si adresse inconnue | **Réponse identique pour toute adresse** ; textes « E-mail envoyé » à reformuler (« Si un compte est associé à… ») |
| Mot de passe | Jauge à 4 niveaux | 8 caractères minimum, lettre + chiffre + caractère spécial ; jauge informative |
| Tenant | Non montré | Créé à l'inscription avec le nom de l'entreprise ; onboarding à la première connexion (hors de ce plan) |
| Responsive | Desktop seulement | Règle : sous 960 px, panneau sombre masqué, logo en haut, formulaire sur fond crème |

## Livraisons

| # | Livraison | Contenu | Critères d'acceptation |
|---|---|---|---|
| **A0** | Prérequis (sans code ; suivi hors dépôt) | Maquette d'inscription mise à jour ; textes « E-mail envoyé » corrigés ; compte Brevo + DKIM/DMARC/SPF + expéditeur validé + clé SMTP ; logos (texte en tracés) ; PNG pour e-mails ; textes CGU / confidentialité | Éléments reçus ; domaine d'envoi authentifié |
| **A1** ✅ livrée | Socle design + connexion | Voir détail ci-dessous | Login conforme à la maquette, desktop et mobile ; `dotnet build` et `dotnet test` verts ; autres pages inchangées |
| **A2** ✅ livrée | E-mail + durcissement | `IEmailSender`, `SmtpEmailSender` (MailKit), Mailpit en dev, outbox `OutboundEmail` + worker, modèles, clés Data Protection en base, rate limiting, `ForwardedHeaders` de production | E-mail de test visible dans Mailpit ; session conservée après redémarrage ; 429 au-delà du seuil |
| **A3** ✅ livrée | Inscription + activation | `PasswordRules`, validateur, `IdentityErrorDescriber` français, champ entreprise, `FullName`, CGU versionnées, rôle Owner, migration, `AuthCodes`, `/register`, `/activate`, connexion d'un compte non activé, purge, onboarding minimal | Parcours inscription → code → connecté ; code faux, expiré, bloqué après 5 essais ; renvoi limité à 60 s ; « Modifier l'e-mail » fonctionne |
| **A4** ✅ livrée | Mot de passe oublié | `/forgot-password`, « E-mail envoyé », `/reset-password`, « Mot de passe modifié », « Lien expiré » ; jeton 30 min ; sessions invalidées ; e-mails | Réponse identique pour toute adresse ; lien à usage unique ; lien expiré détecté dès l'ouverture |
| **A5** ✅ livrée | Finition | Tests de bout en bout (`WebApplicationFactory`), accessibilité, textes centralisés (`AuthMessages`), recette Codespaces | Liste « À valider » remplie |
| **A6** | API d'auth mobile (plus tard) | Jetons d'accès + refresh rotatif, sessions par appareil, endpoints `/api/v1/auth/*` | À cadrer après le choix de la technologie mobile |

Effort A1 à A5 : environ 10 à 12 jours-développeur.

### Livré en A5 (finition)
- **A5.1** : tests de bout en bout (`WebApplicationFactory`, SQLite) : inscription, activation, connexion, mot de passe oublié, isolation des tenants, journaux sans donnée sensible, en-têtes de sécurité, limitation de débit.
- **A5.2** : audit d'accessibilité des écrans (focus sur la première erreur, plus de cadre sur les titres focalisés par programme, bouton œil à libellé fixe + `aria-pressed`, mouvement réduit, cibles tactiles ≥ 24 px), textes tous dans `AuthMessages` (apostrophes typographiques comme sur les maquettes), vérification sans JavaScript, documentation, liste de recette.
- Écarts maquettes restants : voir « Écarts maquettes restants (A5.2) » ci-dessous.

### Écarts maquettes restants (A5.2)
| Écran | Écart | Décision |
|---|---|---|
| Activation, nouveau mot de passe, lien expiré, mot de passe modifié | La maquette change le panneau sombre selon l'écran (titre « Automatisez la relation clients… » à l'activation ; pas de bulles de démonstration sur les trois derniers écrans). L'application affiche le même panneau partout. | **Non corrigé** : `AuthLayout` ne connaît pas la page affichée ; il faut un paramètre de variante porté par chaque page. À planifier avec l'onboarding. |
| Création de compte | Maquette absente de cette livraison (A0 : maquette à mettre à jour avec le champ entreprise). | Page conforme au système de design ; contrôle visuel à faire quand la maquette sera déposée dans `docs/maquettes/`. |
| E-mail envoyé | Maquette : « Nous avons envoyé un e-mail… » ; application : « Si un compte est associé à… ». | **Voulu** (ADR-015, réponse neutre). |
| « Modifier l'e-mail » | Aucune maquette (même gabarit que l'activation). | Voulu. |
| Bordure des champs | `#CDBFA6` sur blanc : 1,8:1 (WCAG 1.4.11 demande 3:1 pour la limite d'un champ). Conforme à la maquette. | **Gardé** par fidélité ; décision design à prendre (`--field-border`, par ex. `#8F8266` ≈ 3:1). |
| Apostrophes | Maquette : typographiques (’). | **Corrigé** dans `AuthMessages`. |
| Cadre noir autour du titre | Visible après navigation (focus du `<h1>`). | **Corrigé** (`auth.css`). |


---

## Détail de la livraison A1 — Socle design + connexion

### Périmètre
- Tokens de design, polices auto-hébergées, logos.
- `AuthLayout` (split-screen) et composants de base.
- **Page de connexion restylée.** Aucun changement de backend.
- **Hors périmètre :** MudBlazor, PWA, `/register` (restylé en A3 avec ses nouveaux champs : elle garde son aspect actuel d'ici là), mot de passe oublié (A4), tout autre module.

### Fichiers à créer

| Fichier | Rôle |
|---|---|
| `wwwroot/css/tokens.css` | Variables CSS de la marque (couleurs, polices, rayons, ombres, espacements) |
| `wwwroot/css/auth.css` | Styles des pages d'authentification, importé uniquement par `AuthLayout` |
| `wwwroot/fonts/` | Space Grotesk (500, 600, 700) et Inter (400, 500, 600), woff2, sous-ensemble latin |
| `wwwroot/css/fonts.css` | `@font-face` avec `font-display: swap` et pile de repli |
| `wwwroot/brand/` | Logos SVG nettoyés (sans métadonnées), favicon, icône 180×180 |
| `wwwroot/auth.js` | Amélioration progressive : bascule œil du mot de passe, bouton « en cours » à l'envoi |
| `Components/Layout/AuthLayout.razor` | Layout split-screen |
| `Components/Auth/AuthShowcase.razor` | Panneau gauche (titre, sous-titre, bulles de démo, anneau de 24 graduations en SVG) |
| `Components/Auth/Logo.razor` | Logo en SVG intégré, paramètre `Variant` (`Dark` / `Light`) |
| `Components/Auth/AuthCard.razor` | Colonne du formulaire (largeur max, centrage, marges de sécurité) |
| `Components/Auth/IconBadge.razor` | Pastille ronde sombre avec icône ambre (enveloppe, clé, horloge, coche) |
| `Components/Auth/TextField.razor` | Champ avec icône, libellé, erreur (`aria-describedby`) |
| `Components/Auth/PasswordField.razor` | Champ mot de passe avec œil, `autocomplete` correct |
| `Components/Auth/PrimaryButton.razor` | Bouton sombre avec flèche ambre, état désactivé |
| `Components/Auth/InlineAlert.razor` | Message d'erreur, rôle `alert`, `aria-live="polite"` |
| `Components/Auth/AuthMessages.cs` | Textes de l'authentification centralisés (français) |

### Fichiers à modifier

| Fichier | Modification |
|---|---|
| `Components/App.razor` | Ajouter les feuilles `tokens.css`, `fonts.css` et le favicon ; `theme-color` passe à `#0F1419` ; référence à `auth.js` |
| `Components/Pages/Login.razor` | `@layout AuthLayout`, utilisation des nouveaux composants ; logique de connexion et `IsLocalUrl` **inchangées** |
| `wwwroot/app.css` | Aucun changement (les autres modules l'utilisent encore) |

### Tokens de départ (échantillonnés sur les maquettes, à ajuster en recette visuelle)

| Token | Valeur |
|---|---|
| `--brand-dark` | `#0F1419` |
| `--brand-cream` | `#F7F1E6` |
| `--brand-amber` | `#FFB224` |
| `--brand-rust` (liens secondaires) | `#9A3412` |
| `--danger` | `#B42318` |
| `--bubble-dark` | `#1D262E` |
| Police titres / boutons | Space Grotesk |
| Police texte | Inter |

Les pages d'authentification n'ont pas de mode sombre : la marque (panneau sombre + fond crème) est fixe. Les tokens sont néanmoins organisés pour qu'un thème sombre de la console soit possible plus tard.

### Comportement de la page de connexion
- Champs : e-mail (`autocomplete="username"`), mot de passe (`autocomplete="current-password"`) avec œil.
- Messages inchangés : identifiants incorrects, compte temporairement verrouillé. Affichage via `InlineAlert`.
- La session reste persistante (14 jours glissants), comme aujourd'hui : la maquette n'a pas de case « Se souvenir de moi ».
- Lien « Créer un compte » vers `/register`.
- Lien « Mot de passe oublié ? » : **non affiché en A1** (la page arrive en A4) ; une ligne à ajouter en A4.
- Titre `h1` conservé pour `FocusOnNavigate`.

### Responsive
- `≥ 960 px` : deux moitiés égales ; panneau gauche sombre avec logo, titre, sous-titre, bulles de démo et anneau décoratif ; formulaire centré à droite (largeur max ≈ 440 px).
- `< 960 px` : panneau gauche masqué ; logo `Light` en haut ; formulaire sur fond crème, pleine largeur avec marges ; `env(safe-area-inset-*)` respectés ; champs et boutons d'au moins 48 px de hauteur.

### Accessibilité
Libellés liés aux champs, erreurs annoncées (`aria-live`), focus visible, ordre de tabulation logique, contrastes vérifiés (ambre sur sombre, texte sur crème), bouton de bascule du mot de passe avec `aria-label` et `aria-pressed`. La page reste utilisable sans JavaScript (seuls l'œil et l'état « en cours » en dépendent).

### Prérequis à fournir avant A1
- Polices Space Grotesk et Inter en woff2 (à télécharger depuis Google Fonts ou fontsource, licence OFL) à placer dans `wwwroot/fonts/`.
- SVG des logos avec le texte **converti en tracés** (sinon le logo est intégré en SVG en ligne, où la police est chargée).
- Aucun accès réseau nécessaire pour le code lui-même.

### Tests
- Les tests existants restent verts (`dotnet test`) : aucun code métier n'est touché.
- Les tests de bout en bout de la page arrivent en A5 (`WebApplicationFactory`).
- Recette manuelle (liste « À valider » ci-dessous).

### À valider sur Codespaces
- `dotnet build` et `dotnet test` verts.
- `/login` correspond à la maquette sur un écran large, puis en réduisant la fenêtre sous 960 px et sur un téléphone.
- Connexion correcte → redirection vers l'accueil ou vers `ReturnUrl` local ; `ReturnUrl` externe ignoré.
- Mauvais mot de passe → message d'erreur ; 5 échecs → message de verrouillage.
- Œil du mot de passe fonctionnel ; page utilisable avec JavaScript désactivé.
- Les pages Conversations, Catalogue, Canaux et Paramètres s'affichent comme avant.
- Aucune requête vers un domaine tiers (polices comprises) dans l'onglet Réseau.

### Commit suggéré
`feat(auth): socle design 24Agent, AuthLayout et page de connexion (A1)`
