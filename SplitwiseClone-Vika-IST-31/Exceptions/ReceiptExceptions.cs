namespace SplitwiseClone.Exceptions;

public class ForbiddenException(string message) : Exception(message);

public class StorageUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public class ExpenseNotFoundException(int expenseId)
    : NotFoundException("Expense", expenseId);

public class ReceiptNotFoundException(int expenseId)
    : NotFoundException("Receipt", expenseId);