using CrossLab.Contracts.Nodes;
using CrossLab.Domain.Nodes;

namespace CrossLab.Application.Nodes;

public static class RegisterNodeRequestValidator
{
    /// <returns>Field errors keyed by property name; empty when valid.</returns>
    public static Dictionary<string, string[]> Validate(RegisterNodeRequest? request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request is null)
        {
            errors["body"] = ["Request body is required."];
            return errors;
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            errors[nameof(request.Name)] = ["Name is required."];
        }
        else if (request.Name.Trim().Length > ExecutionNode.MaxNameLength)
        {
            errors[nameof(request.Name)] = [$"Name must be at most {ExecutionNode.MaxNameLength} characters."];
        }

        if (request.Capabilities is { Count: > 64 })
        {
            errors[nameof(request.Capabilities)] = ["At most 64 capabilities are allowed."];
        }

        return errors;
    }
}
