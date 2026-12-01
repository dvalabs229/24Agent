namespace DvaLabs.Agent24.Domain;

public enum ChannelType { WhatsAppUnofficial = 1, WhatsAppCloud = 2 }

public enum ChannelStatus { Disconnected = 0, Pairing = 1, Connected = 2 }

public enum ConversationMode { Agent = 0, Human = 1, Paused = 2 }

public enum MessageDirection { Inbound = 0, Outbound = 1 }

public enum MessageSender { Customer = 0, Agent = 1, Human = 2, System = 3 }

public enum MessageStatus { Pending = 0, Sent = 1, Delivered = 2, Read = 3, Failed = 4 }

public enum CatalogItemKind { Product = 0, Service = 1 }

/// <summary>Usage d'un code à usage unique (<see cref="Entities.AuthCode"/>). Un code n'est valable que pour son usage.</summary>
public enum AuthCodePurpose { Activation = 1 }
