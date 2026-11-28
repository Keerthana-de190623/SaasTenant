using System.ComponentModel.DataAnnotations;

namespace SaasTenant.Api.Validation;

public static class RequestValidation
{
    public static Dictionary<string, string[]>? Validate<T>(T model)
    {
        var results = new List<ValidationResult>();
        if (Validator.TryValidateObject(model!, new ValidationContext(model!), results, validateAllProperties: true))
            return null;

        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var result in results)
        {
            var members = result.MemberNames.Any() ? result.MemberNames : new[] { "Model" };
            foreach (var member in members)
            {
                if (!errors.TryGetValue(member, out var messages))
                    errors[member] = messages = new List<string>();

                messages.Add(result.ErrorMessage ?? "Invalid value.");
            }
        }

        return errors.ToDictionary(
            entry => entry.Key,
            entry => entry.Value.Distinct().ToArray(),
            StringComparer.Ordinal);
    }
}
