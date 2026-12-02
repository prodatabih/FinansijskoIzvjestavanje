namespace FinIzv.Domain.Common;

/// <summary>
/// Rezultat poslovne operacije bez bacanja izuzetka za očekivane greške validacije ili toka.
/// </summary>
public readonly record struct OperationResult<T>
{
    public bool IsSuccess { get; }
    public T? Value { get; }
    public string? ErrorCode { get; }
    public string? ErrorMessage { get; }
    public int StatusCode { get; }

    private OperationResult(T value)
    {
        IsSuccess = true;
        Value = value;
        StatusCode = 200;
    }

    private OperationResult(string errorCode, string errorMessage, int statusCode)
    {
        IsSuccess = false;
        ErrorCode = errorCode;
        ErrorMessage = errorMessage;
        StatusCode = statusCode;
    }

    public static OperationResult<T> Ok(T value) => new(value);

    public static OperationResult<T> Fail(string code, string message, int statusCode = 400) =>
        new(code, message, statusCode);
}
