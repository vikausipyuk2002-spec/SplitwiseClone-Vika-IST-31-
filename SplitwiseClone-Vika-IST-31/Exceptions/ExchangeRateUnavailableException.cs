namespace SplitwiseClone.Exceptions;

public class ExchangeRateUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);