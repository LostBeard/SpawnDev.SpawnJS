# JSException

**Namespace:** `SpawnDev.SpawnJS.JSObjects`  
**Inherits:** `Exception`  
**Source:** `JSObjects/Error.cs`  

> A .Net exception that represents a Javascript Error and makes the Error information available if needed

Every call into Javascript that fails throws it, awaited or not. `Name` tells the kinds of errors apart:

```csharp
try
{
    using var file = await folder.GetFileHandle("settings.json");
}
catch (JSException e) when (e.Name == "NotFoundError")
{
    // no such file yet
}
```

For a call that is not awaited, the `InnerException` is .Net's own `System.Runtime.InteropServices.JavaScript.JSException`. Up to 3.0.20 such a call threw that one directly, without a name.

## Constructors

| Signature | Description |
|---|---|
| `JSException(Error error)` | Creates a new Exception to represent a Javascript Error |
| `JSException(string message, string? name)` | Creates a new Exception to represent a Javascript Error |
| `JSException(string message, string? name, Exception? innerException)` | Creates a new Exception to represent a Javascript Error, with the exception it was made from |

## Properties

| Property | Type | Access | Description |
|---|---|---|---|
| `Message` | `override string` | get | Returns the error message |
| `Name` | `string` | get | Returns the Error type name |
| `Error` | `Error?` | get | The Javascript Error this exception represents |
| `Stack` | `string?` | get | A non-standard property for a stack trace. |
| `Cause` | `Error?` | get | Error cause indicating the reason why the current error is thrown - usually another caught error. For user-created Error objects, this is the value provided as the cause property of the constructor's second argument. |
| `ColumnNumber` | `int?` | get | A non-standard Mozilla property for the column number in the line that raised this error. |
| `FileName` | `string?` | get | A non-standard Mozilla property for the path to the file that raised this error. |
| `LineNumber` | `int?` | get | A non-standard Mozilla property for the line number in the file that raised this error. |

## Methods

| Method | Return Type | Description |
|---|---|---|
| `ToString()` | `string` | Returns the Error toString() value, followed by the inner exception and the stack trace when there is an inner exception |
| `ToException()` | `JSException` | Creates a new .Net exception to represent the error |

