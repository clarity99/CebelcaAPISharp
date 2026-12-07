using System.Net;
using System.Net.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CebelcaAPI
{
  public sealed class CebelcaApiException : HttpRequestException
  {
    public bool IsDuplicateInvoiceNumber { get; }

    public CebelcaApiException(HttpStatusCode statusCode, string response)
      : base($"Cebelca API returned HTTP {(int)statusCode} ({statusCode}).")
    {
      if (statusCode != HttpStatusCode.Forbidden)
        return;

      try
      {
        var error = JArray.Parse(response);
        IsDuplicateInvoiceNumber = error.Count == 2
          && error[0].Type == JTokenType.String && (string)error[0] == "validation"
          && error[1] is JObject fields && fields.Count == 1 && fields["title"]?.Type == JTokenType.String
          && (string)fields["title"] == "not-unique-value-title";
      }
      catch (JsonException)
      {
        // Non-JSON error pages remain ordinary HTTP failures, never safe-to-retry validation errors.
      }
    }
  }
}
