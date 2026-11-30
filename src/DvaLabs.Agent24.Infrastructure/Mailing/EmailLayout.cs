using System.Text;

namespace DvaLabs.Agent24.Infrastructure.Mailing;

/// <summary>Élément de contenu d'un e-mail ; chaque élément sait s'afficher en HTML et en texte.</summary>
internal abstract record EmailBlock;

internal sealed record ParagraphBlock(string Text) : EmailBlock;

/// <summary>Code à recopier (affiché en grand, chiffres espacés).</summary>
internal sealed record CodeBlock(string Code) : EmailBlock;

/// <summary>Bouton d'action. Le lien est aussi affiché en clair dessous : certains clients bloquent les boutons.</summary>
internal sealed record ButtonBlock(string Label, string Url) : EmailBlock;

/// <param name="Preheader">Texte d'aperçu dans la liste de messages : jamais de code ni de lien.</param>
/// <param name="FooterReason">Pourquoi la personne reçoit ce message (pied de page).</param>
internal sealed record EmailContent(
    string Subject,
    string Preheader,
    string Heading,
    IReadOnlyList<EmailBlock> Blocks,
    string FooterReason);

/// <summary>
/// Mise en page commune des e-mails : HTML à tableaux avec CSS en ligne (seule méthode fiable dans tous les
/// clients), sans feuille de style, script ni police distante, et version texte brut.
/// Les couleurs sont celles de la marque (wwwroot/css/tokens.css). Les valeurs dynamiques sont toujours échappées.
/// </summary>
internal static class EmailLayout
{
    private const string Dark = "#0F1419";
    private const string Cream = "#F7F1E6";
    private const string Amber = "#FFB224";
    private const string Rust = "#9A3412";
    private const string Muted = "#4B4538";
    private const string Border = "#E4D9C3";
    private const string CodeBorder = "#CDBFA6";

    private const string Font = "-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Helvetica,Arial,sans-serif";
    private const string Mono = "'SFMono-Regular',Menlo,Consolas,'Courier New',monospace";

    public const string BrandName = "24Agent";
    public const string Publisher = "24Agent by DVA Labs";
    public const string AutomaticNotice = "Cet e-mail est envoyé automatiquement : merci de ne pas y répondre.";

    /// <param name="logoUrl">URL absolue du logo PNG ; sans elle, le nom de la marque est écrit en texte.</param>
    public static (string Html, string Text) Render(EmailContent content, string? logoUrl) =>
        (RenderHtml(content, logoUrl), RenderText(content));

    /// <summary>Échappe une valeur pour l'insérer dans du HTML (contenu ou attribut entre guillemets doubles).</summary>
    public static string Encode(string value) =>
        value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private static string RenderHtml(EmailContent content, string? logoUrl)
    {
        var sb = new StringBuilder(4096);

        sb.Append("<!DOCTYPE html>\n");
        sb.Append("<html lang=\"fr\">\n<head>\n");
        sb.Append("<meta charset=\"utf-8\">\n");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        sb.Append("<meta name=\"color-scheme\" content=\"light\">\n");
        sb.Append("<meta name=\"supported-color-schemes\" content=\"light\">\n");
        sb.Append("<title>").Append(Encode(content.Subject)).Append("</title>\n");
        sb.Append("</head>\n");
        sb.Append("<body style=\"margin:0;padding:0;background-color:").Append(Cream).Append(";\">\n");

        // Texte d'aperçu caché : il s'affiche dans la liste des messages, à côté de l'objet.
        sb.Append("<div style=\"display:none;max-height:0;max-width:0;overflow:hidden;opacity:0;font-size:1px;line-height:1px;mso-hide:all;\">")
          .Append(Encode(content.Preheader)).Append("</div>\n");

        sb.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"background-color:")
          .Append(Cream).Append(";\">\n<tr><td align=\"center\" style=\"padding:32px 16px;\">\n");
        sb.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"max-width:560px;\">\n");

        // Logo.
        sb.Append("<tr><td align=\"center\" style=\"padding:0 0 24px 0;\">");
        if (logoUrl is not null)
        {
            // Fichier 3x (654x192) affiché en 218x64 : net sur les écrans haute densité.
            sb.Append("<img src=\"").Append(Encode(logoUrl)).Append("\" width=\"218\" height=\"64\" alt=\"").Append(BrandName)
              .Append("\" style=\"display:block;width:218px;height:64px;border:0;outline:none;text-decoration:none;font-family:")
              .Append(Font).Append(";font-size:28px;font-weight:700;color:").Append(Dark).Append(";\">");
        }
        else
        {
            sb.Append("<span style=\"font-family:").Append(Font).Append(";font-size:32px;line-height:40px;font-weight:700;\">")
              .Append("<span style=\"color:").Append(Amber).Append(";\">24</span>")
              .Append("<span style=\"color:").Append(Dark).Append(";\">Agent</span></span>");
        }
        sb.Append("</td></tr>\n");

        // Carte de contenu.
        sb.Append("<tr><td style=\"background-color:#FFFFFF;border:1px solid ").Append(Border)
          .Append(";border-top:4px solid ").Append(Amber).Append(";border-radius:16px;padding:40px 32px;font-family:").Append(Font).Append(";color:").Append(Dark).Append(";\">\n");
        sb.Append("<h1 style=\"margin:0 0 20px 0;font-family:").Append(Font)
          .Append(";font-size:24px;line-height:30px;font-weight:700;color:").Append(Dark).Append(";\">")
          .Append(Encode(content.Heading)).Append("</h1>\n");

        foreach (var block in content.Blocks)
            AppendHtmlBlock(sb, block);

        sb.Append("</td></tr>\n");

        // Pied de page.
        sb.Append("<tr><td align=\"center\" style=\"padding:24px 16px 0 16px;font-family:").Append(Font)
          .Append(";font-size:12px;line-height:18px;color:").Append(Muted).Append(";\">\n");
        sb.Append("<p style=\"margin:0 0 8px 0;\">").Append(Encode(content.FooterReason)).Append("</p>\n");
        sb.Append("<p style=\"margin:0 0 8px 0;\">").Append(Encode(AutomaticNotice)).Append("</p>\n");
        sb.Append("<p style=\"margin:0;\">").Append(Encode(Publisher)).Append("</p>\n");
        sb.Append("</td></tr>\n");

        sb.Append("</table>\n</td></tr>\n</table>\n</body>\n</html>\n");
        return sb.ToString();
    }

    private static void AppendHtmlBlock(StringBuilder sb, EmailBlock block)
    {
        switch (block)
        {
            case ParagraphBlock p:
                sb.Append("<p style=\"margin:0 0 16px 0;font-family:").Append(Font)
                  .Append(";font-size:16px;line-height:24px;color:").Append(Dark).Append(";\">")
                  .Append(Encode(p.Text)).Append("</p>\n");
                break;

            case CodeBlock c:
                // Le dernier espacement de lettres s'ajoute à droite : on le compense à gauche pour centrer visuellement.
                sb.Append("<table role=\"presentation\" align=\"center\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"margin:8px auto 24px auto;\">")
                  .Append("<tr><td align=\"center\" style=\"background-color:").Append(Cream)
                  .Append(";border:1px solid ").Append(CodeBorder)
                  .Append(";border-radius:12px;padding:16px 18px 16px 28px;font-family:").Append(Mono)
                  .Append(";font-size:36px;line-height:44px;font-weight:700;letter-spacing:10px;color:").Append(Dark).Append(";\">")
                  .Append(Encode(c.Code)).Append("</td></tr></table>\n");
                break;

            case ButtonBlock b:
                sb.Append("<table role=\"presentation\" align=\"center\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"margin:8px auto 24px auto;\">")
                  .Append("<tr><td align=\"center\" bgcolor=\"").Append(Amber).Append("\" style=\"background-color:").Append(Amber)
                  .Append(";border-radius:10px;\"><a href=\"").Append(Encode(b.Url))
                  .Append("\" target=\"_blank\" style=\"display:inline-block;padding:14px 28px;font-family:").Append(Font)
                  .Append(";font-size:16px;line-height:20px;font-weight:700;color:").Append(Dark)
                  .Append(";text-decoration:none;border-radius:10px;\">").Append(Encode(b.Label)).Append("</a></td></tr></table>\n");
                sb.Append("<p style=\"margin:0 0 16px 0;font-family:").Append(Font)
                  .Append(";font-size:13px;line-height:20px;color:").Append(Muted).Append(";\">")
                  .Append("Le bouton ne fonctionne pas ? Copiez ce lien dans la barre d’adresse de votre navigateur :<br>")
                  .Append("<a href=\"").Append(Encode(b.Url)).Append("\" target=\"_blank\" style=\"color:").Append(Rust)
                  .Append(";word-break:break-all;\">").Append(Encode(b.Url)).Append("</a></p>\n");
                break;

            default:
                throw new InvalidOperationException("Élément d'e-mail inconnu.");
        }
    }

    private static string RenderText(EmailContent content)
    {
        var sb = new StringBuilder(1024);
        sb.Append(BrandName).Append("\n\n");
        sb.Append(content.Heading).Append("\n\n");

        foreach (var block in content.Blocks)
        {
            switch (block)
            {
                case ParagraphBlock p:
                    sb.Append(p.Text).Append("\n\n");
                    break;
                case CodeBlock c:
                    sb.Append("    ").Append(c.Code).Append("\n\n");
                    break;
                case ButtonBlock b:
                    sb.Append(b.Label).Append(" :\n").Append(b.Url).Append("\n\n");
                    break;
                default:
                    throw new InvalidOperationException("Élément d'e-mail inconnu.");
            }
        }

        sb.Append("--\n");
        sb.Append(content.FooterReason).Append('\n');
        sb.Append(AutomaticNotice).Append('\n');
        sb.Append(Publisher).Append('\n');
        return sb.ToString();
    }
}
