using Cairn.V1;

namespace Cairn.Server.Accounts;

/// <summary>Whose token a call came with, and what it may do.</summary>
public sealed record Caller(Guid UserId, Guid TokenId, string? ComputerId, IReadOnlySet<Right> Rights)
{
    public bool May(Right right) => Rights.Contains(right);

    /// <summary>The caller of a call that needs a token. The rules have checked it before the call runs.</summary>
    public static Caller Of(HttpContext http) => http.Features.Get<Caller>() ?? throw new InvalidOperationException("A call without a rule asked for its caller.");

    internal static void Set(HttpContext http, Caller caller) => http.Features.Set(caller);
}

/// <summary>What a call needs. Every call has exactly one of these; one without is refused (<see cref="Protocol.CallRules"/>).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NeedsRightAttribute(Right right) : Attribute
{
    public Right Right { get; } = right;
}

/// <summary>Any token will do.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NeedsTokenAttribute : Attribute;

/// <summary>Open to anybody.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NeedsNothingAttribute : Attribute;
