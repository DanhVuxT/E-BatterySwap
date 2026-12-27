using FluentValidation;
namespace EBatterySwap.Application.Common.Validation;
public static class ValidationGuard
{
    public static async Task CheckAsync<T>(IValidator<T> validator, T request, CancellationToken ct)
    {
        var result = await validator.ValidateAsync(request, ct);
        if (!result.IsValid)
            throw new Exceptions.ValidationException(result.Errors.GroupBy(x => x.PropertyName)
                .ToDictionary(x => x.Key, x => x.Select(e => e.ErrorMessage).Distinct().ToArray()));
    }
}
