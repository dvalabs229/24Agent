namespace DvaLabs.Agent24.Domain;

/// <summary>Le canal de messagerie vu par le client (ADR-017). Valeurs persistées : ne jamais les renuméroter.</summary>
public enum ChannelKind { WhatsApp = 1, Messenger = 2, Instagram = 3, Telegram = 4, Email = 5 }

/// <summary>Le fournisseur technique qui porte un canal (ADR-017). Valeurs persistées : ne jamais les renuméroter.</summary>
public enum ChannelProvider { Wuzapi = 1, WhatsAppCloud = 2, MetaGraph = 3, TelegramBot = 4, Smtp = 5 }

/// <summary>Nature d'un message ou d'une pièce jointe (docs/08, ADR-019). Valeurs persistées : ne jamais les renuméroter.</summary>
public enum MessageKind { Text = 0, Image = 1, Audio = 2, Document = 3, Sticker = 4, System = 5 }

/// <summary>Traitement d'une pièce jointe (téléchargement, stockage, transcription…). Valeurs persistées : ne jamais les renuméroter.</summary>
public enum AttachmentProcessingStatus { Pending = 0, Ready = 1, Failed = 2 }

public enum ChannelStatus { Disconnected = 0, Pairing = 1, Connected = 2 }

public enum ConversationMode { Agent = 0, Human = 1, Paused = 2 }

/// <summary>Pourquoi une conversation réclame un humain (docs/08). Valeurs persistées : ne jamais les renuméroter. Absence de motif = pas d'attention requise.</summary>
public enum AttentionKind
{
    HumanRequested = 1,
    Complaint = 2,
    OutOfPolicy = 3,
    AgentUnsure = 4,
    PaymentIssue = 5,
    QuotaExceeded = 6,
    Other = 7
}

public enum MessageDirection { Inbound = 0, Outbound = 1 }

public enum MessageSender { Customer = 0, Agent = 1, Human = 2, System = 3 }

public enum MessageStatus { Pending = 0, Sent = 1, Delivered = 2, Read = 3, Failed = 4 }

public enum CatalogItemKind { Product = 0, Service = 1 }

/// <summary>Usage d'un code à usage unique (<see cref="Entities.AuthCode"/>). Un code n'est valable que pour son usage.</summary>
public enum AuthCodePurpose { Activation = 1 }

/// <summary>
/// État d'une tâche de fond (ADR-020). Valeurs persistées : ne jamais les renuméroter.
/// Failed = échec d'une tentative, nouvel essai programmé (RunAt) ; Abandoned = tentatives épuisées.
/// </summary>
public enum BackgroundJobStatus { Pending = 0, Running = 1, Succeeded = 2, Failed = 3, Abandoned = 4 }

/// <summary>Origine d'un <see cref="Entities.ExternalEvent"/> : un canal de messagerie ou un compte de paiement (ADR-020). Valeurs persistées : ne jamais les renuméroter.</summary>
public enum ExternalEventSource { Channel = 1, Payment = 2 }
