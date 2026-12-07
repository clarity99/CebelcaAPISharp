using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CebelcaAPI
{
  public class CebelcaPartner
  {
    public string Id { get; set; }
    public string Name { get; set; }
    public string Email { get; set; }
    public string Street { get; set; }
    public string City { get; set; }
    public string Postal { get; set; }
    public string TaxNo { get; set; }
  }

  public class CebelcaSalesLocation
  {
    public string Id { get; set; }
    public string LocationId { get; set; }
    public string RegisterId { get; set; }
    public string Name { get {
        return $"{LocationId}-{RegisterId}";
      } }
  }

  public class CebelcaInvoiceLine
  {
    public string Id { get; set; }
    public string Title { get; set; }
    public decimal Price { get; set; }
    public decimal Qty { get; set; }
    public string Mu { get; set; }
    public decimal Discount { get; set; }
    public string Vat { get; set; }
    public string Konto { get; set; }
    public string TaxType { get; set; }
    public string IdInvoiceSent { get; set; }
  }

  public class CebInvoice
  {
    public string id { get; set; }
    public string title { get; set; }
    public DateTime date_served { get; set; }
    public DateTime date_sent { get; set; }
    public DateTime date_to_pay { get; set; }
    public decimal amount { get; set; }
    public string id_partner { get; set; }
    public IDictionary<string, object> fields { get; set; } = new Dictionary<string, object>();

    public static CebInvoice FromCebelcaJson(JToken invoice)
    {
      var knownFields = new HashSet<string>(StringComparer.Ordinal)
      {
        "id", "title", "date_served", "date_sent", "date_to_pay", "amount", "id_partner"
      };

      return new CebInvoice
      {
        id = invoice["id"]?.Value<string>(),
        title = invoice["title"]?.Value<string>(),
        date_served = ParseDate(invoice["date_served"]),
        date_sent = ParseDate(invoice["date_sent"]),
        date_to_pay = ParseDate(invoice["date_to_pay"]),
        amount = invoice["amount"]?.ToObject<decimal?>() ?? 0,
        id_partner = invoice["id_partner"]?.Value<string>(),
        fields = invoice.Children<JProperty>()
          .Where(property => !knownFields.Contains(property.Name))
          .ToDictionary(property => property.Name, property => ToPlainValue(property.Value))
      };
    }

    private static DateTime ParseDate(JToken token)
    {
      var raw = token?.Value<string>();
      return DateTime.TryParse(raw, out var result) ? result : default;
    }

    private static object ToPlainValue(JToken token)
    {
      if (token.Type == JTokenType.Null) return null;
      if (token.Type == JTokenType.Array) return token.Select(ToPlainValue).ToList();
      if (token.Type == JTokenType.Object) return token.Children<JProperty>()
        .ToDictionary(property => property.Name, property => ToPlainValue(property.Value));
      return ((JValue)token).Value;
    }
  }

  public class CebelcaPayment
  {
    public string Id { get; set; }
    public string InvoiceId { get; set; }
    public DateTime DateOfPayment { get; set; }
    public decimal Amount { get; set; }
    public int PaymentMethodId { get; set; }
  }


  public interface ICebelcaAPISharp
  {
    Task<byte[]> GetPDF(string id);
    Task<string> AddInvoiceHead(string partnerId, string idDocumentExt, DateTime dateSent, DateTime dateServed, DateTime dateToPay, bool paid = false, string docType = "0");
    Task<string> GetNextInvoiceNo();
    Task<CebInvoice> GetInvoice(int id);
    Task<IEnumerable<CebelcaPartner>> GetPartners();
    Task<IEnumerable<CebelcaSalesLocation>> GetSalesLocations();
    Task SendInvoiceByEmail(string invoiceId, string to, string subject, string content);
    Task<string> AddInvoiceLine(string invoiceId, string title, string measuringUnit, string qty, decimal price, string vat, string discount);
    Task<IEnumerable<CebelcaInvoiceLine>> GetInvoiceLines(string invoiceId);
    Task UpdateInvoiceLine(string lineId, string invoiceId, string title, string measuringUnit, string qty, decimal price, string vat, string discount, string taxType = "EXM", string konto = "");
    Task<string> AddPayment(string invoiceId, DateTime dateOfPayment, decimal amount, string paymentMethod);
    Task<IEnumerable<CebelcaPayment>> GetPayments(string invoiceId);
    Task<string> IssueInvoiceNoFiscalization(string invoiceId, string no = "", string docType = "0");
    Task<string> IssueInvoiceFiscalization(string invoiceId, string idLocation, string opTaxId, string opName, string invoiceNo = "", bool test_mode = false, string docType = "0");
    Task<string> AddPartner(string name, string email, string street, string city, string postal);
    Task UpdatePartner(string id, string name, string email, string street, string city, string postal, string taxNo = "");
    Task<IEnumerable<CebInvoice>> GetAllInvoices();
  }

  public interface ICebelcaClientFactory                                                                                          
  {                                                                                                                               
    ICebelcaAPISharp Create(string apiKey);                                                                                     
  }                                                                                                                               
                                                                                                                                 
  public class CebelcaClientFactory : ICebelcaClientFactory                                                                       
  {                                                                                                                               
    private readonly ILoggerFactory _loggerFactory;                                                                             
    public CebelcaClientFactory(ILoggerFactory loggerFactory) => _loggerFactory = loggerFactory;                                
    public ICebelcaAPISharp Create(string apiKey) =>                                                                            
      new CebelcaAPISharp(apiKey, _loggerFactory.CreateLogger<CebelcaAPISharp>());                                            
  }  
  
  public class CebelcaAPISharp : ICebelcaAPISharp
  {
    private string _key = "";
    private readonly ILogger<CebelcaAPISharp> _logger;
    public CebelcaAPISharp(string key, ILogger<CebelcaAPISharp> logger = null)
    {
      _key = key;
      if (logger != null)
      {
        _logger = logger;
      }
      else
      {
        _logger = new NullLogger<CebelcaAPISharp>();
      }

    }
    private async Task<string> APICall(string region, string method, Dictionary<string, string> postvalues, string method2 = null, bool logResponseBody = true)
    {
      using (var client = new HttpClient())
      {
        var byteArray = Encoding.ASCII.GetBytes($"{_key}:x");
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", Convert.ToBase64String(byteArray));
        var url = $"https://www.cebelca.biz/API?_r={region}&_m={method}";
        if (method2 != null) url += $"&_m2={method2}";
        var content = new FormUrlEncodedContent(postvalues);
        _logger.LogInformation("calling {url}. data: {data}", url, await content.ReadAsStringAsync());
        var response = await client.PostAsync(url, content);
        
        var responseString = await response.Content.ReadAsStringAsync();
        if (logResponseBody)
          _logger.LogInformation("response: {response}", responseString);
        else
          // Bulk listings carry other documents' amounts, dates and partners; log only their shape.
          _logger.LogInformation("response: HTTP {StatusCode}, {Length} characters (body not logged)", (int)response.StatusCode, responseString.Length);
        if (!response.IsSuccessStatusCode)
        {
          var error = new CebelcaApiException(response.StatusCode, responseString);
          if (error.IsDuplicateInvoiceNumber)
            throw error;
          // Every other failure keeps the runtime's own exception, which carries HttpRequestException.StatusCode.
          response.EnsureSuccessStatusCode();
        }
        return responseString;

      }
    }

    public async Task<byte[]> GetPDF(string id)
    {
      using (var client = new HttpClient())
      {
        var byteArray = Encoding.ASCII.GetBytes($"{_key}:x");
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", Convert.ToBase64String(byteArray));
        var url = $"https://www.cebelca.biz/API-pdf?id={id}&format=pdf&doctitle=Ra%C4%8Dun%20%C5%A1t.&lang=si&res=invoice-sent";
        var response = await client.GetAsync(url);
        if (response.IsSuccessStatusCode)
        {
          var responseByteArr = await response.Content.ReadAsByteArrayAsync();
          return responseByteArr;
        } else
        {
          throw new Exception("Cebelca error!");
        }

      }
    }

    public async Task<string> AddInvoiceHead(string partnerId, string idDocumentExt, DateTime dateSent, DateTime dateServed, DateTime dateToPay, bool paid = false, string docType = "0")
    {
      Thread.CurrentThread.CurrentCulture = new CultureInfo("sl-SI");
      var values = new Dictionary<string, string>
            {
                { "date_sent",dateSent.ToShortDateString() },
                { "date_served",dateServed.ToShortDateString() },
                { "date_to_pay", dateToPay.ToShortDateString()  },
                { "id_partner", partnerId },
                { "id_document_ext", idDocumentExt },
                { "doctype", docType }
            };
      if (paid)
      {
        values.Add("payment", "paid");
        values.Add("payment_act", "1");
      }
      var ret = await APICall("invoice-sent", "insert-smart-2", values);
      var json = JArray.Parse(ret);
      var retname = (json[0][0] as JObject).Properties().First().Name;
      if (retname != "id")
        throw new Exception("Error from api: " + ret);
      var id = json[0][0]["id"].Value<string>();
      return id;

    }

    public async Task<string> GetNextInvoiceNo()
    {
      Thread.CurrentThread.CurrentCulture = new CultureInfo("sl-SI");
      var values = new Dictionary<string, string>
            {
               { "doctype", "0"},
               { "year", DateTime.Now.Year.ToString() },
              
            };
    
      var ret = await APICall("invoice-sent", "select-next-title", values);
      var json = JArray.Parse(ret);
      var retname = (json[0][0] as JObject).Properties().First().Name;
      if (retname != "proposed_title")
        throw new Exception("Error from api: " + ret);
      var id = json[0][0]["proposed_title"].Value<string>();
      return id;

    }

    public async Task<CebInvoice> GetInvoice(int id)
    {
      Thread.CurrentThread.CurrentCulture = new CultureInfo("sl-SI");
      var values = new Dictionary<string, string>
      {
          { "id", id.ToString()},
             
      };

      var ret = await APICall("invoice-sent", "select-one", values);
      var json = JArray.Parse(ret);
      var retname = (json[0][0] as JObject).Properties().First().Name;
      if (retname != "id")
        throw new Exception("Error from api: " + ret);
      return CebInvoice.FromCebelcaJson(json[0][0]);

    }

    private static string GetOptionalString(JToken token, string fieldName)
    {
      return token[fieldName]?.Value<string>();
    }

    private static string GetRequiredString(JToken token, string fieldName, string fullResponse)
    {
      var value = GetOptionalString(token, fieldName);
      if (string.IsNullOrWhiteSpace(value))
        throw new Exception($"Error from api: missing or empty '{fieldName}' field. Response: {fullResponse}");
      return value;
    }

    private static string FirstNonEmpty(params string[] values)
    {
      return values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
    }

    public async Task<IEnumerable<CebelcaPartner>> GetPartners()
    {
      var values = new Dictionary<string, string>();
      var ret = await APICall("partner", "select-all", values);

      var json = JArray.Parse(ret);
      if (!json.Any() || !json[0].Any())
        throw new Exception("Error from api (no data): " + ret);
      var retname = (json[0][0] as JObject).Properties().First().Name;
      if (retname != "id")
        throw new Exception("Error from api: " + ret);

      var l = json[0].Select(x => new CebelcaPartner
      {
        Id = GetRequiredString(x, "id", ret),
        Name = GetRequiredString(x, "name", ret),
        Email = GetOptionalString(x, "email"),
        Street = GetOptionalString(x, "street"),
        City = GetOptionalString(x, "city"),
        Postal = GetOptionalString(x, "postal"),
        TaxNo = FirstNonEmpty(GetOptionalString(x, "taxnum"), GetOptionalString(x, "tax_no"), GetOptionalString(x, "tax_no_si"))
      }).ToList();
      return l;
    }

    public async Task<IEnumerable<CebelcaSalesLocation>> GetSalesLocations()
    {
        var values = new Dictionary<string, string>();
        var ret = await APICall("sales-location", "select-all", values);

        var json = JArray.Parse(ret);
        if (!json.Any() || !json[0].Any())
          throw new Exception("Error from api (no data): " + ret);
      var retname = (json[0][0] as JObject).Properties().First().Name;
        if (retname != "id")
            throw new Exception("Error from api: " + ret);
        var id = json[0][0]["id"].Value<string>();
        //var l = new List<CebelcaPartner>();
        var l = json[0].Select(x => new CebelcaSalesLocation
        {
            Id = x["id"].Value<string>(),
            LocationId = x["location_id"].Value<string>(),
            RegisterId = x["register_id"].Value<string>()
        }).ToList();
        return l;
    }

    public async Task SendInvoiceByEmail(string invoiceId, string to, string subject, string content)
    {
      Thread.CurrentThread.CurrentCulture = new CultureInfo("sl-SI");
      var values = new Dictionary<string, string>
            {
                { "id_invoice_sent", invoiceId},
                { "mto", to},
                { "msubj", subject },
                { "docformat", "pdf"},
                { "doctitle", "Račun št."},
                { "lang", "si"},
                { "content", content},
                { "format", "pdf"}
            };
      var ret = await APICall("mailer", "push-invoice-sent-doc", values);

    }

    public async Task<string> AddInvoiceLine(string invoiceId, string title, string measuringUnit, string qty, decimal price, string vat, string discount)
    {
      Thread.CurrentThread.CurrentCulture = new CultureInfo("sl-SI");
      var cultureInfo = new CultureInfo("sl-SI"); // Slovenian culture
      var customFormat = "#,0.00000000;-#,0.00000000";
      var priceString = price.ToString(customFormat, cultureInfo);
      var values = new Dictionary<string, string>
            {
                { "title",title },
                { "mu",measuringUnit },
                { "qty",qty },
                { "id_invoice_sent", invoiceId },
                { "price", priceString },
                { "vat", vat },
                { "discount", discount },
            };
      var ret = await APICall("invoice-sent-b", "insert-into", values);
      var json = JArray.Parse(ret);
      var retname = (json[0][0] as JObject).Properties().First().Name;
      if (retname != "id")
        throw new Exception("Error from api: " + ret);
      var id = json[0][0]["id"].Value<string>();
      return id;

    }

    public async Task<IEnumerable<CebelcaInvoiceLine>> GetInvoiceLines(string invoiceId)
    {
      Thread.CurrentThread.CurrentCulture = new CultureInfo("sl-SI");
      var values = new Dictionary<string, string>
            {
                { "id_invoice_sent", invoiceId },
            };
      var ret = await APICall("invoice-sent-b", "select-of-more", values);
      var json = JArray.Parse(ret);
      if (!json.Any() || !json[0].Any())
        return Enumerable.Empty<CebelcaInvoiceLine>();
      var retname = (json[0][0] as JObject).Properties().First().Name;
      if (retname != "id")
        throw new Exception("Error from api: " + ret);
      return json[0].Select(x => new CebelcaInvoiceLine
      {
        Id = x["id"]?.Value<string>(),
        Title = x["title"]?.Value<string>(),
        Price = x["price"]?.Value<decimal>() ?? 0,
        Qty = x["qty"]?.Value<decimal>() ?? 0,
        Mu = x["mu"]?.Value<string>(),
        Discount = x["discount"]?.Value<decimal>() ?? 0,
        Vat = x["vat"]?.Value<string>(),
        Konto = x["konto"]?.Value<string>(),
        TaxType = x["tax_type"]?.Value<string>(),
        IdInvoiceSent = invoiceId,
      }).ToList();
    }

    public async Task UpdateInvoiceLine(string lineId, string invoiceId, string title, string measuringUnit, string qty, decimal price, string vat, string discount, string taxType = "EXM", string konto = "")
    {
      var priceString = price.ToString("G", CultureInfo.InvariantCulture);
      var values = new Dictionary<string, string>
            {
                { "id", lineId },
                { "title", title },
                { "price", priceString },
                { "qty", qty },
                { "mu", measuringUnit },
                { "discount", discount },
                { "konto", konto },
                { "vat", vat },
                { "id_invoice_sent", invoiceId },
                { "tax_type", taxType },
            };
      var ret = await APICall("invoice-sent-b", "update", values, "select-of-more");
      if (!ret.TrimStart().StartsWith("["))
        throw new Exception("Error from api: " + ret);
      var json = JArray.Parse(ret);
      var retname = (json[0][0] as JObject).Properties().First().Name;
      if (retname != "id")
        throw new Exception("Error from api: " + ret);
    }

    public async Task<string> AddPayment(string invoiceId, DateTime dateOfPayment, decimal amount, string paymentMethod)
    {
      Thread.CurrentThread.CurrentCulture = new CultureInfo("sl-SI");
      var values = new Dictionary<string, string>
            {
                { "date_of",dateOfPayment.ToShortDateString() },
                { "amount",amount.ToString() },

                { "id_invoice_sent", invoiceId },
                { "id_payment_method", paymentMethod},

            };
      var ret = await APICall("invoice-sent-p", "insert-into", values);
      if (string.IsNullOrWhiteSpace(ret))
        throw new Exception("Cebelca API returned empty response for AddPayment");
      var json = JArray.Parse(ret);
      var retname = (json[0][0] as JObject).Properties().First().Name;
      if (retname != "id")
        throw new Exception("Error from api: " + ret);
      var id = json[0][0]["id"].Value<string>();
      return id;

    }

    public async Task<IEnumerable<CebelcaPayment>> GetPayments(string invoiceId)
    {
      Thread.CurrentThread.CurrentCulture = new CultureInfo("sl-SI");
      var values = new Dictionary<string, string>
            {
                { "id_invoice_sent", invoiceId },
            };
      var ret = await APICall("invoice-sent-p", "select-of-more", values);
      var json = JArray.Parse(ret);
      if (!json.Any() || !json[0].Any())
        return Enumerable.Empty<CebelcaPayment>();
      var retname = (json[0][0] as JObject).Properties().First().Name;
      if (retname != "id")
        throw new Exception("Error from api: " + ret);
      return json[0].Select(x => new CebelcaPayment
      {
        Id = x["id"]?.Value<string>(),
        InvoiceId = x["id_invoice_sent"]?.Value<string>(),
        DateOfPayment = x["date_of"]?.Value<DateTime>() ?? default,
        Amount = x["amount"]?.Value<decimal>() ?? 0,
        PaymentMethodId = x["id_payment_method"]?.Value<int>() ?? 0,
      }).ToList();
    }

    public async Task<string> IssueInvoiceNoFiscalization(string invoiceId, string no="", string docType = "0")
    {
      Thread.CurrentThread.CurrentCulture = new CultureInfo("sl-SI");
      var values = new Dictionary<string, string>
            {

                { "id", invoiceId },
                { "doctype", docType},
                { "title", no},
            };
      var ret = await APICall("invoice-sent", "finalize-invoice-2015", values);
      var json = JArray.Parse(ret);
      var retname = (json[0][0] as JObject).Properties().First().Name;
      if (retname != "new_title")
        throw new Exception("Error from api: " + ret);
      var id = json[0][0]["new_title"].Value<string>();
      return id;

    }

    public async Task<string> IssueInvoiceFiscalization(string invoiceId, string idLocation, string opTaxId, string opName, string invoiceNo = "", bool test_mode = false, string docType = "0")
    {
      Thread.CurrentThread.CurrentCulture = new CultureInfo("sl-SI");
      var values = new Dictionary<string, string>
            {

                { "id", invoiceId },
                { "id_location", idLocation },
                { "op-tax-id", opTaxId },
                { "op-name", opName },
                { "fiscalize", "1" },
                { "test_mode", test_mode ? "1" : "0" },
                { "title", invoiceNo},
                { "doctype", docType },

            };
      var ret = await APICall("invoice-sent", "finalize-invoice", values);
      var json = JArray.Parse(ret);
      var retname = (json[0][0] as JObject).Properties().First().Name;
      if (retname != "docnum")
        throw new Exception("Error from api: " + ret);
      var id = json[0][0]["docnum"].Value<string>();
      var eor = json[0][0]["eor"].Value<string>();
      return id;

    }

    public async Task<IEnumerable<CebInvoice>> GetAllInvoices()
    {
      Thread.CurrentThread.CurrentCulture = new CultureInfo("sl-SI");
      var all = new List<CebInvoice>();
      for (int page = 0; page < 1000; page++)
      {
        var values = new Dictionary<string, string>
        {
          { "filter", "all" },
          { "company", "0" },
          { "page", page.ToString() },
          { "doctype", "-999" },
          { "datefrom", "" },
          { "dateto", "" },
        };
        var ret = await APICall("invoice-sent", "select-all-by", values, logResponseBody: false);
        // The listing holds other documents' amounts, dates and partners: never put it in an exception
        // message, which callers log.
        JArray json;
        try
        {
          json = JArray.Parse(ret);
        }
        catch (Newtonsoft.Json.JsonException)
        {
          throw new Exception($"Unexpected Cebelca invoice listing response on page {page} (not a JSON array).");
        }
        if (!json.Any() || !json[0].Any())
          break;
        if (!(json[0] is JArray rows) || rows.Any(row => !(row is JObject o) || o["id"] == null))
          throw new Exception($"Unexpected Cebelca invoice listing response on page {page} (rows without id).");
        var batch = rows.Select(CebInvoice.FromCebelcaJson).ToList();
        if (batch.Count == 0)
          break;
        all.AddRange(batch);
      }
      _logger.LogInformation("Cebelca invoice listing returned {Count} documents", all.Count);
      return all;
    }

    public async Task<string> AddPartner(string name, string email, string street, string city,
      string postal)
    {
      Thread.CurrentThread.CurrentCulture = new CultureInfo("sl-SI");
      var values = new Dictionary<string, string>
            {

                { "name", name },
                { "email", email },
                { "street", street },
                { "city", city },
                { "postal", postal },
                

            };
      var ret = await APICall("partner", "assure", values);
      var json = JArray.Parse(ret);
      var retname = (json[0][0] as JObject).Properties().First().Name;
      if (retname != "id")
        throw new Exception("Error from api: " + ret);
      var id = json[0][0]["id"].Value<string>();
      return id;

    }

    public async Task UpdatePartner(string id, string name, string email, string street, string city, string postal, string taxNo = "")
    {
      Thread.CurrentThread.CurrentCulture = new CultureInfo("sl-SI");
      var existingPartner = await GetPartnerForUpdate(id);
      var resolvedPostal = postal ?? GetPartnerUpdateValue(existingPartner, "postal");
      var resolvedCity = NormalizeCity(city, ref resolvedPostal);
      var hasTaxNo = !string.IsNullOrWhiteSpace(taxNo);
      var values = new Dictionary<string, string>
            {
                { "id", id },
                { "name", name ?? string.Empty },
                { "street", street ?? string.Empty },
                { "city", resolvedCity },
                { "postal", resolvedPostal },
                { "custaddr", GetPartnerUpdateValue(existingPartner, "custaddr") },
                { "country", GetPartnerUpdateValue(existingPartner, "country") },
                { "vatbound", hasTaxNo ? "1" : "0" },
                { "vatid", taxNo ?? string.Empty },
                { "payment_period", GetPartnerUpdateValue(existingPartner, "payment_period") },
                { "bankacc", GetPartnerUpdateValue(existingPartner, "bankacc") },
                { "bic_bei", GetPartnerUpdateValue(existingPartner, "bic_bei") },
                { "reg_num", GetPartnerUpdateValue(existingPartner, "reg_num") },
                { "internal_id", GetPartnerUpdateValue(existingPartner, "internal_id") },
                { "phone", GetPartnerUpdateValue(existingPartner, "phone") },
                { "email", email ?? string.Empty },
                { "website", GetPartnerUpdateValue(existingPartner, "website") },
                { "notes", GetPartnerUpdateValue(existingPartner, "notes") },
                { "disabled", GetPartnerUpdateValue(existingPartner, "disabled") },
                { "disct", GetPartnerUpdateValue(existingPartner, "disct") },
                { "lang", GetPartnerUpdateValue(existingPartner, "lang") },
                { "pdfpwd", GetPartnerUpdateValue(existingPartner, "pdfpwd") },
                { "id_pricelist", GetPartnerUpdateValue(existingPartner, "id_pricelist") },
                { "external_id", GetPartnerUpdateValue(existingPartner, "external_id") },
                { "filter", "all" },
                { "page", "0" },
                { "f", "all" },
            };
      var ret = await APICall("partner", "update-new", values, "select-all-safe");
      if (string.IsNullOrWhiteSpace(ret))
        throw new Exception("Cebelca API returned empty response for UpdatePartner");
      var json = JArray.Parse(ret);
      if (!json.Any() || !json[0].Any())
        throw new Exception("Error from api (no data): " + ret);
      var retname = (json[0][0] as JObject).Properties().First().Name;
      if (retname != "id")
        throw new Exception("Error from api: " + ret);
    }

    private async Task<JToken> GetPartnerForUpdate(string id)
    {
      var ret = await APICall("partner", "select-all", new Dictionary<string, string>());
      var json = JArray.Parse(ret);
      if (!json.Any() || !json[0].Any())
        throw new Exception("Error from api (no data): " + ret);

      var partner = json[0].FirstOrDefault(x => string.Equals(GetOptionalString(x, "id"), id, StringComparison.Ordinal));
      if (partner == null)
        throw new Exception($"Error from api: partner '{id}' was not found");

      return partner;
    }

    private static string GetPartnerUpdateValue(JToken partner, string fieldName)
    {
      var value = partner[fieldName];
      return value == null || value.Type == JTokenType.Null ? string.Empty : value.Value<string>() ?? string.Empty;
    }

    private static string NormalizeCity(string city, ref string postal)
    {
      var normalizedCity = city?.Trim() ?? string.Empty;
      var normalizedPostal = postal?.Trim() ?? string.Empty;
      var separatorIndex = normalizedCity.IndexOf(' ');

      if (separatorIndex > 0)
      {
        var prefix = normalizedCity.Substring(0, separatorIndex);
        if (prefix.Length == 4 && prefix.All(char.IsDigit))
        {
          postal = prefix;
          return normalizedCity.Substring(separatorIndex + 1).TrimStart();
        }
      }

      if (!string.IsNullOrWhiteSpace(normalizedPostal) &&
          normalizedCity.StartsWith(normalizedPostal + " ", StringComparison.OrdinalIgnoreCase))
      {
        normalizedCity = normalizedCity.Substring(normalizedPostal.Length + 1).TrimStart();
      }

      postal = normalizedPostal;
      return normalizedCity;
    }

  }
}
