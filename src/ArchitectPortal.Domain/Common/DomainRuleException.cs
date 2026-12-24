namespace ArchitectPortal.Domain.Common;

/// <summary>A business rule was broken. The message is written for the person using the screen.</summary>
public class DomainRuleException(string message) : Exception(message);

/// <summary>The record does not exist, or the current user may not see it.</summary>
public class NotFoundException() : Exception("Record not found.");
