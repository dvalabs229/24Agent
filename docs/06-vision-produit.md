# 06 — Vision produit

> Source : document « Agent commercial numérique : contexte et solution » et maquettes de la console (tableau de bord, conversations, fiche client). Ce document fixe **ce que le produit fait** ; le comment est dans `07-architecture-cible.md`.

## Problème
Les entreprises qui vendent en ligne reçoivent des centaines de messages par jour sur plusieurs canaux. Avec une équipe trop petite, l'employé saute d'une conversation et d'une application à l'autre : clients insatisfaits, oublis, fatigue.

## Solution
Un **agent commercial numérique** fondé sur un LLM :
1. **Centralise** toutes les conversations, quel que soit le canal, dans une seule console.
2. **Répond** lui-même aux clients, en s'appuyant sur le catalogue et les règles de l'entreprise.
3. **Escalade** vers un humain quand c'est nécessaire (demande de responsable, réclamation, remise hors politique, incertitude).
4. **Agit** (version 2) : prend la commande, génère le lien de paiement, confirme le paiement.

L'employé supervise au lieu de répondre à chaque message : il prend la main, remet l'agent, suit l'activité.

## Utilisateurs
- **Propriétaire** : configure l'entreprise, l'agent, les canaux ; voit tout.
- **Membre de l'équipe** (plus tard) : prend en charge des conversations. Les droits fins viendront avec le module Équipe.
- **Client final** : écrit sur WhatsApp (puis d'autres canaux) ; ne voit jamais la console. En version 2, il ouvre une page publique de paiement.

## Périmètre par version

| Fonction | Version | Lot |
|---|---|---|
| Authentification, entreprise, isolation par tenant | 1 | fait |
| Connexion WhatsApp, réception et envoi | 1 | fait (à refondre : A) |
| Catalogue, paramètres de l'entreprise, FAQ, horaires | 1 | fait (à adapter) |
| Messages riches : photos, vocaux, documents | 1 | A, E |
| Agent qui répond avec outils (catalogue, paramètres, horaires) | 1 | B |
| Escalade avec motif typé, alerte, prise en charge, remise de l'agent | 1 | B, D |
| Console (shell, conversations, fiche client) | 1 | C |
| Tableau de bord, notifications (cloche, SMS), quota et recharge | 1 | D |
| Compréhension des vocaux et des images envoyées par le client | 1 | E |
| Commandes et devis | 2 | F |
| Paiement en ligne (Mobile Money), confirmation automatique | 2 | F |
| Autres canaux (Telegram, Messenger, Instagram, e-mail) | 1 → 2 | G, au fil de l'eau |
| Application mobile native (push) | 2 | après la console |

## Parcours type (boutique « Shop »)
1. Un client voit un produit sur Instagram et écrit.
2. L'agent répond au premier message, renseigne, convainc, envoie des photos du catalogue.
3. Le client veut commander : l'agent enregistre la commande (prix et total calculés par le code).
4. L'agent propose les moyens de paiement configurés par l'entreprise.
5. Mobile Money : une page publique récapitule le panier avec « Payer ma commande » ; le paiement est confirmé par l'agrégateur ; l'agent envoie la confirmation.

## Principes produit
- **L'agent n'invente jamais** : information absente de la base ⇒ il le dit, escalade, et la question est enregistrée pour que l'entreprise complète ses informations.
- **L'humain garde la main** : il prend la conversation à tout moment ; un message du responsable coupe l'agent ; la remise de l'agent est une action explicite.
- **Le modèle propose, le code décide** pour tout ce qui touche à l'argent et au stock.
- **Une conversation = une session de 24 h** pour le quota (ADR-022).
- **Transparence** : le client sait qu'il parle à un agent si l'entreprise le choisit ; les messages de l'agent sont toujours marqués comme tels dans la console.

## Hors périmètre (pour l'instant)
Facturation en ligne des forfaits, application mobile, fusion automatique de clients, campagnes sortantes et modèles de messages marketing, multilingue de l'interface (le français d'abord), droits fins par rôle.

## Questions ouvertes
- Fournisseur SMS pour les alertes hors ligne (Lot D).
- Langues parlées des clients (fon, yoruba à l'oral) et qualité de transcription (Lot E).
- Écrans Commandes, Paiements, devis, page publique de paiement, application mobile : maquettes à fournir (Lots C et F).
