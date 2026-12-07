namespace AgenticCommerce.Domain;

public sealed class ForbiddenAccessException(string message) : Exception(message);

public sealed class GovernanceBlockedException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed class NotFoundException(string message) : Exception(message);

public sealed class BusinessRuleException(string message) : Exception(message);
