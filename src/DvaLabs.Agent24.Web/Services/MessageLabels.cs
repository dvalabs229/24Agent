using DvaLabs.Agent24.Application.Abstractions;
using DvaLabs.Agent24.Domain;

namespace DvaLabs.Agent24.Web.Services;

/// <summary>Libellés de la pastille affichée à la place du texte pour un média sans légende.</summary>
public static class MessageLabels
{
    public static string MediaChip(MessageView message)
    {
        var first = message.Attachments.Count > 0 ? message.Attachments[0] : null;
        var label = message.Kind switch
        {
            MessageKind.Image => "Photo",
            MessageKind.Audio => "Message vocal",
            MessageKind.Document => "Document",
            MessageKind.Sticker => "Sticker",
            MessageKind.System => "Message système",
            // Texte vide d'un message d'avant les messages riches : on ne sait pas de quel média il s'agissait.
            _ => "Pièce jointe"
        };
        return first?.DurationSeconds is { } seconds && message.Kind == MessageKind.Audio
            ? $"{label} · {Duration(seconds)}"
            : label;
    }

    /// <summary>Durée courte : « 0:07 », « 2:05 », « 1:02:03 » à partir d'une heure.</summary>
    public static string Duration(int seconds)
    {
        var span = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return span.TotalHours >= 1
            ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}"
            : $"{span.Minutes}:{span.Seconds:00}";
    }
}
