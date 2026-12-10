namespace OrderTracking.Application.Exceptions;

/// <summary>
/// Lançada quando o pedido não pôde ser entregue ao broker de mensagens.
/// A API traduz para 503 Service Unavailable (o cliente pode tentar novamente).
/// </summary>
public sealed class MessagingUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);
