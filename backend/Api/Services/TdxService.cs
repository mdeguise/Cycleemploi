using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using TremblantLifecycle.Api.Models.Entities;

namespace TremblantLifecycle.Api.Services;

public class TdxService : ITdxService
{
    /// <summary>Maps our TdxD365RoleCheckboxes long-form catalog names (used in our own admin UI for
    /// clarity) to the short labels the real TDX form uses as row names when a submission's
    /// Description table is rendered — confirmed against a real historical "D365 - Access" ticket for
    /// the Procurement roles; the rest (Accounts Payable/GL/Financial Reporting/AR) are inferred by
    /// the same "strip the section prefix and parenthetical" pattern the confirmed ones follow.</summary>
    private static readonly Dictionary<string, string> RoleShortLabels = new()
    {
        [TdxD365RoleCheckboxes.ProcurementApproverRequester] = "Approver/Requester",
        [TdxD365RoleCheckboxes.ProcurementProjectManager] = "Project Manager",
        [TdxD365RoleCheckboxes.ProcurementReceiver] = "Receiver",
        [TdxD365RoleCheckboxes.AccountsPayableAccess] = "Accounts Payable Access",
        [TdxD365RoleCheckboxes.GeneralLedgerJePreparer] = "JE Preparer / Accountant",
        [TdxD365RoleCheckboxes.GeneralLedgerJeReviewer] = "JE Reviewer / Sr. Accountant",
        [TdxD365RoleCheckboxes.FinancialReportingResortSpecific] = "Resort Specific",
        [TdxD365RoleCheckboxes.FinancialReportingDenverCorp] = "Denver/Corp",
        [TdxD365RoleCheckboxes.AccountsReceivableClerk] = "Clerk",
        [TdxD365RoleCheckboxes.AccountsReceivableManager] = "Manager",
    };
    private readonly HttpClient _http;
    private readonly TdxOptions _options;
    private readonly ITicketTemplateService _templates;
    private readonly IEmployeeFieldsService _employeeFields;
    private readonly IMemoryCache _cache;

    public TdxService(HttpClient http, IOptions<TdxOptions> options, ITicketTemplateService templates, IEmployeeFieldsService employeeFields, IMemoryCache cache)
    {
        _http = http;
        _options = options.Value;
        _templates = templates;
        _employeeFields = employeeFields;
        _cache = cache;
    }

    public async Task<int> CreateTicketAsync(Request request, RequestEmployee employee, string requesterName, string requesterEmail, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.Username) || string.IsNullOrWhiteSpace(_options.Password))
        {
            throw new TdxTicketException("TDX username/password not configured.");
        }

        var token = await GetTokenAsync(ct);
        var requesterUid = await LookupRequesterUidAsync(requesterEmail, token, ct);

        // Also sent as the ticket's Due date (EndDate below) — for Onboarding/Réactivation this is
        // "Date d'entrée prévue"; for Offboarding it's "Quelle est la dernière journée de travail de
        // l'employé", confirmed against a real test ticket (EndDate maps to the "Due" column/field).
        var isOffboarding = request.RequestType == RequestType.Offboarding;
        var effectiveDate = isOffboarding
            ? request.OffboardingDetail?.DerniereJournee
            : request.OnboardingDetail?.DateEntreePrevue;
        var effectiveDateText = effectiveDate is { } date ? date.ToString("yyyy-MM-dd") : null;

        var titleKey = isOffboarding ? TicketTemplateKeys.TdxTitleOffboarding : TicketTemplateKeys.TdxTitleOnboarding;
        var descriptionKey = isOffboarding ? TicketTemplateKeys.TdxDescriptionOffboarding : TicketTemplateKeys.TdxDescriptionOnboarding;
        var titleTemplate = await _templates.GetContentAsync(titleKey, ct);
        var descriptionTemplate = await _templates.GetContentAsync(descriptionKey, ct);

        var values = await _employeeFields.ResolveAsync(employee, ct);
        values["RequestTypeLabel"] = request.RequestType.ToFrenchLabel();
        values["DateEffective"] = effectiveDateText;
        values["Applications"] = JoinOrNull(request.ApplicationsDetail?.Applications.Select(x => x.Value));

        var access = request.AccessDetail;
        values["SystemesAcces"] = JoinOrNull(access?.Systemes.Select(x => x.Value));
        values["ZonesBadge"] = access?.BadgeZones;
        values["PosHebergement"] = JoinOrNull(access?.PosHebergement.Select(x => x.Value));
        values["Stationnement"] = access?.Stationnement;
        values["JustificationAcces"] = access?.Justification;
        values["CodeAlarmeDetails"] = access?.CodeAlarmeDetails;
        values["Equipements"] = JoinOrNull(request.EquipmentDetail?.Equipements.Select(x => x.Value));

        if (isOffboarding)
        {
            var d = request.OffboardingDetail;
            values["CommentairesIT"] = d?.CommentairesIT;
            values["CommentairesStationnement"] = d?.CommentairesStationnement;
            values["CommentairesPuceAcces"] = d?.CommentairesPuceAcces;
            values["CommentairesRedingote"] = d?.CommentairesRedingote;
            values["RaisonArret"] = d?.RaisonArret;
            values["DetailsRaison"] = d?.DetailsRaison;
            values["Reembaucheriez"] = d?.Reembaucheriez;
        }
        else
        {
            var d = request.OnboardingDetail;
            values["CommentairesIT"] = d?.CommentairesIT;
            values["CommentairesStationnement"] = d?.CommentairesStationnement;
            values["CommentairesPuceAcces"] = d?.CommentairesPuceAcces;
            values["CommentairesRedingote"] = d?.CommentairesRedingote;
        }

        var title = TicketTemplateRenderer.RenderInline(titleTemplate, values);
        // Same flag for IT when the "poste de retour" is outside the employee's regular positions (see RhApprovalNotice).
        var description = RhApprovalNotice.Html(request, forIt: true) + TicketTemplateRenderer.RenderInline(descriptionTemplate, values);

        var payload = new
        {
            FormID = _options.FormId,
            Title = title,
            Description = description,
            // The onboarding/réactivation/termination description template now carries real HTML
            // (<b>/<br>/<h4>, same approach as the D365 Access ticket's table below) instead of the
            // plain-text "\n" it used to — this tells TDX to render it, not escape it.
            IsRichHtml = true,
            RequestorName = requesterName,
            RequestorEmail = requesterEmail,
            RequestorUid = requesterUid,
            AccountID = _options.AccountId,
            ResponsibleGroupID = _options.ResponsibleGroupId,
            ResponsibleGroupName = _options.ResponsibleGroupName,
            EndDate = effectiveDate?.ToDateTime(TimeOnly.MinValue)
        };

        return await PostTicketAsync(payload, token, ct);
    }

    /// <summary>The "D365 - Access" form (FormID 10799) doesn't use TDX custom attributes for its
    /// visible fields — a real submission bakes them all into the ticket Description as an HTML
    /// table instead (confirmed by inspecting a real historical ticket on this form). This replicates
    /// that same table structure/row order so an automated ticket looks like a manually-submitted
    /// one. Rows for optional fields (AP Access Details, Additional Legal Entities, Default Shipping
    /// Address, Additional Details or Comments) are only included when there's a value, matching
    /// what real submissions do; unchecked roles don't get a row at all — only checked ones appear,
    /// each with value "True".</summary>
    public async Task<int> CreateD365AccessTicketAsync(D365AccessTicketInput input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.Username) || string.IsNullOrWhiteSpace(_options.Password))
        {
            throw new TdxTicketException("TDX username/password not configured.");
        }

        var token = await GetTokenAsync(ct);
        var requesterUid = await LookupRequesterUidAsync(input.RequesterEmail, token, ct);

        var rows = new List<(string Label, string Value)>
        {
            ("Requested on behalf of:", $"{input.RequesterName} <{input.RequesterEmail}>"),
            ("Resort", "Tremblant"),
            ("Access Type", input.AccessType),
            ("Levy Employee", input.LevyEmployee ? "Yes" : "No"),
            ("User's Legal Name", input.EmployeeName),
            ("User's Email Address", input.EmployeeEmail),
        };
        if (!string.IsNullOrWhiteSpace(input.JobTitle))
        {
            rows.Add(("Job Title", input.JobTitle));
        }
        rows.Add(("Resort", "Tremblant"));
        rows.Add(("Department Number", input.DepartmentNumber));
        rows.Add(("Legal Entity", input.LegalEntity));
        if (!string.IsNullOrWhiteSpace(input.ManagerName))
        {
            rows.Add(("Manager's Name", input.ManagerName));
        }
        if (input.StartDate is { } startDate)
        {
            rows.Add(("User's Start Date", startDate.ToDateTime(TimeOnly.MinValue).ToString("dddd, MMMM d, yyyy")));
        }
        foreach (var role in input.Roles)
        {
            var shortLabel = RoleShortLabels.GetValueOrDefault(role, role);
            rows.Add((shortLabel, "True"));
        }
        if (!string.IsNullOrWhiteSpace(input.ApAccessDetails))
        {
            rows.Add(("AP Access Details", input.ApAccessDetails));
        }
        if (!string.IsNullOrWhiteSpace(input.AdditionalLegalEntities))
        {
            rows.Add(("Additional Legal Entities Needing Access To", input.AdditionalLegalEntities));
        }
        // Row order from here down (Default Shipping Address, Approval Limit, Additional Details
        // or Comments) confirmed against a real historical "D365 - Access" ticket.
        if (!string.IsNullOrWhiteSpace(input.DefaultShippingAddress))
        {
            rows.Add(("Default Shipping Address", input.DefaultShippingAddress));
        }
        rows.Add(("Approval Limit", input.ApprovalLimit.ToString("C0", System.Globalization.CultureInfo.GetCultureInfo("en-US"))));
        if (!string.IsNullOrWhiteSpace(input.Comments))
        {
            rows.Add(("Additional Details or Comments", input.Comments));
        }

        var sb = new StringBuilder();
        sb.Append("<table class=\"table table-hover table-striped\">");
        sb.Append("<thead><tr><th colspan=\"2\">&nbsp;</th></tr></thead><tbody>");
        foreach (var (label, value) in rows)
        {
            sb.Append("<tr><td><strong>").Append(WebUtility.HtmlEncode(label)).Append("</strong></td><td>")
              .Append(WebUtility.HtmlEncode(value)).Append("</td></tr>");
        }
        sb.Append("</tbody></table>");

        var payload = new Dictionary<string, object?>
        {
            ["FormID"] = _options.D365AccessFormId,
            ["Title"] = $"{input.EmployeeName} - D365 Access",
            ["Description"] = sb.ToString(),
            ["IsRichHtml"] = true,
            ["RequestorName"] = input.RequesterName,
            ["RequestorEmail"] = input.RequesterEmail,
            ["RequestorUid"] = requesterUid,
            ["AccountID"] = _options.AccountId,
            ["ResponsibleGroupID"] = input.AwaitingAccount ? _options.ResponsibleGroupId : _options.D365AccessResponsibleGroupId,
            ["ResponsibleGroupName"] = input.AwaitingAccount ? _options.ResponsibleGroupName : _options.D365AccessResponsibleGroupName
        };
        // No AD account yet: Tremblant IT holds the ticket until the account exists (see ReleaseD365TicketAsync).
        if (input.AwaitingAccount) payload["StatusID"] = _options.OnHoldStatusId;

        // Waiting ticket: TDX e-mails the responsible group (Tremblant IT), who has something to do. Not the requester.
        return await PostTicketAsync(payload, token, ct, input.AwaitingAccount ? "?NotifyResponsible=true" : "");
    }

    public async Task ReleaseD365TicketAsync(int ticketId, string employeeEmail, bool notifyGroup, CancellationToken ct)
    {
        var token = await GetTokenAsync(ct);

        using var get = new HttpRequestMessage(HttpMethod.Get, $"{_options.BaseUrl}/api/{_options.AppId}/tickets/{ticketId}");
        get.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var current = await _http.SendAsync(get, ct);
        var currentBody = await current.Content.ReadAsStringAsync(ct);
        if (!current.IsSuccessStatusCode)
        {
            throw new TdxTicketException($"TDX returned {(int)current.StatusCode} {current.ReasonPhrase} reading ticket {ticketId}: {currentBody}");
        }
        using var doc = JsonDocument.Parse(currentBody);
        var description = doc.RootElement.GetProperty("Description").GetString() ?? "";

        var operations = new List<object>
        {
            new { op = "replace", path = "/ResponsibleGroupID", value = (object)_options.D365AccessResponsibleGroupId },
            new { op = "replace", path = "/StatusID", value = (object)_options.NewStatusId },
        };
        // If someone already edited the cell by hand the placeholder is gone: leave their text, the comment says the address.
        if (description.Contains(D365AccessTicketInput.PendingEmailText, StringComparison.Ordinal))
        {
            operations.Add(new { op = "replace", path = "/Description", value = (object)description.Replace(D365AccessTicketInput.PendingEmailText, WebUtility.HtmlEncode(employeeEmail)) });
        }

        using var patch = new HttpRequestMessage(HttpMethod.Patch, $"{_options.BaseUrl}/api/{_options.AppId}/tickets/{ticketId}?notifyNewResponsible={(notifyGroup ? "true" : "false")}")
        {
            Content = JsonContent.Create(operations)
        };
        patch.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _http.SendAsync(patch, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            throw new TdxTicketException($"TDX returned {(int)response.StatusCode} {response.ReasonPhrase} releasing ticket {ticketId}: {body}");
        }
    }

    /// <summary>Fixed subject for every ticket created through the "Besoin d'aide?" form — lets IT
    /// spot at a glance that a ticket came from this app rather than a generic incident.</summary>
    private const string HelpTicketTitle = "MODIFICATION CYCLE EMPLOI";

    public async Task<int> CreateHelpTicketAsync(string requesterName, string requesterEmail, string description, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.Username) || string.IsNullOrWhiteSpace(_options.Password))
        {
            throw new TdxTicketException("TDX username/password not configured.");
        }

        var token = await GetTokenAsync(ct);
        var requesterUid = await LookupRequesterUidAsync(requesterEmail, token, ct);

        var payload = new
        {
            FormID = _options.FormId,
            Title = HelpTicketTitle,
            Description = description,
            RequestorName = requesterName,
            RequestorEmail = requesterEmail,
            RequestorUid = requesterUid,
            AccountID = _options.AccountId,
            ResponsibleGroupID = _options.HelpTicketResponsibleGroupId,
            ResponsibleGroupName = _options.HelpTicketResponsibleGroupName,
            PriorityID = _options.HelpTicketPriorityId,
            Attributes = new[]
            {
                new { ID = _options.HelpTicketCategoryAttributeId, Value = _options.HelpTicketCategoryChoiceId.ToString() },
                new { ID = _options.HelpTicketSubCategoryAttributeId, Value = _options.HelpTicketSubCategoryChoiceId.ToString() }
            }
        };

        return await PostTicketAsync(payload, token, ct);
    }

    public async Task<int> CreateAccountReactivationTicketAsync(string sam, string displayName, string requesterName, string requesterEmail, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.Username) || string.IsNullOrWhiteSpace(_options.Password))
        {
            throw new TdxTicketException("TDX username/password not configured.");
        }

        var token = await GetTokenAsync(ct);
        var requesterUid = await LookupRequesterUidAsync(requesterEmail, token, ct);

        var payload = new
        {
            FormID = _options.FormId,
            Title = $"Réactiver le compte {sam}",
            Description = $"Réactivation demandée pour le compte AD {displayName} ({sam}), depuis l'écran Comptes AD.",
            RequestorName = requesterName,
            RequestorEmail = requesterEmail,
            RequestorUid = requesterUid,
            AccountID = _options.AccountId,
            ResponsibleGroupID = _options.ResponsibleGroupId,
            ResponsibleGroupName = _options.ResponsibleGroupName
        };

        return await PostTicketAsync(payload, token, ct);
    }

    public async Task<string?> TryLookupPersonUidAsync(string email, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(_options.Username) || string.IsNullOrWhiteSpace(_options.Password))
        {
            return null;
        }

        try
        {
            var token = await GetTokenAsync(ct);
            return await LookupRequesterUidAsync(email, token, ct);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task<int> PostTicketAsync(object payload, string token, CancellationToken ct, string query = "")
    {
        using var requestMessage = new HttpRequestMessage(HttpMethod.Post, $"{_options.BaseUrl}/api/{_options.AppId}/tickets{query}")
        {
            Content = JsonContent.Create(payload)
        };
        requestMessage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await _http.SendAsync(requestMessage, ct);
        var responseBody = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new TdxTicketException($"TDX returned {(int)response.StatusCode} {response.ReasonPhrase}: {responseBody}");
        }

        using var doc = JsonDocument.Parse(responseBody);
        return doc.RootElement.GetProperty("ID").GetInt32();
    }

    public async Task AddFeedEntryAsync(int ticketId, string comments, CancellationToken ct)
    {
        var token = await GetTokenAsync(ct);
        using var requestMessage = new HttpRequestMessage(HttpMethod.Post, $"{_options.BaseUrl}/api/{_options.AppId}/tickets/{ticketId}/feed")
        {
            Content = JsonContent.Create(new { Comments = comments, IsPrivate = false, IsRichHtml = false, Notify = Array.Empty<string>() })
        };
        requestMessage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await _http.SendAsync(requestMessage, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            throw new TdxTicketException($"TDX returned {(int)response.StatusCode} {response.ReasonPhrase} adding a comment: {body}");
        }
    }

    private const string TokenCacheKey = "tdx:auth-token";

    /// <summary>Cached for 20 minutes. Without this, listing N tickets means N auth round-trips —
    /// TDX issues a fresh JWT per call and the list view would spend most of its time authenticating.
    /// Well inside TDX's own token lifetime, and a stale token simply fails the one call that used
    /// it rather than corrupting anything.</summary>
    private async Task<string> GetTokenAsync(CancellationToken ct)
    {
        if (_cache.TryGetValue<string>(TokenCacheKey, out var cached) && !string.IsNullOrEmpty(cached))
        {
            return cached;
        }

        var fresh = await FetchTokenAsync(ct);
        _cache.Set(TokenCacheKey, fresh, TimeSpan.FromMinutes(20));
        return fresh;
    }

    /// <summary>TDX StatusClass, per its API: 1 New, 2 InProcess, 5 OnHold are all still live work;
    /// 3 Completed and 4 Cancelled are done. StatusName is the instance's own wording, shown as-is so
    /// the screen reflects what TDX says rather than only our two-way summary.</summary>
    public async Task<LiveTicketStatus> GetTicketStatusAsync(int ticketId, CancellationToken ct)
    {
        try
        {
            var token = await GetTokenAsync(ct);
            using var requestMessage = new HttpRequestMessage(HttpMethod.Get, $"{_options.BaseUrl}/api/{_options.AppId}/tickets/{ticketId}");
            requestMessage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using var response = await _http.SendAsync(requestMessage, ct);
            if (!response.IsSuccessStatusCode) return LiveTicketStatus.Unknown;

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root = doc.RootElement;
            var label = root.TryGetProperty("StatusName", out var nameEl) ? nameEl.GetString() : null;

            if (!root.TryGetProperty("StatusClass", out var classEl)) return LiveTicketStatus.Unknown;

            return classEl.GetInt32() switch
            {
                1 or 2 or 5 => new LiveTicketStatus(LiveTicketState.Open, label ?? "Ouvert"),
                3 or 4 => new LiveTicketStatus(LiveTicketState.Closed, label ?? "Fermé"),
                _ => LiveTicketStatus.Unknown
            };
        }
        catch
        {
            // Never throws by contract — see ITdxService.
            return LiveTicketStatus.Unknown;
        }
    }

    private async Task<string> FetchTokenAsync(CancellationToken ct)
    {
        using var response = await _http.PostAsJsonAsync($"{_options.BaseUrl}/api/auth", new
        {
            Username = _options.Username,
            Password = _options.Password
        }, ct);

        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new TdxTicketException($"TDX auth returned {(int)response.StatusCode} {response.ReasonPhrase}: {body}");
        }

        // Response is a raw JWT string, not JSON-wrapped (Content-Type: text/plain) — used as-is.
        return body.Trim();
    }

    private async Task<string> LookupRequesterUidAsync(string requesterEmail, string token, CancellationToken ct)
    {
        using var requestMessage = new HttpRequestMessage(
            HttpMethod.Get,
            $"{_options.BaseUrl}/api/people/lookup?searchText={Uri.EscapeDataString(requesterEmail)}");
        requestMessage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await _http.SendAsync(requestMessage, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new TdxTicketException($"TDX people lookup returned {(int)response.StatusCode} {response.ReasonPhrase}: {body}");
        }

        var people = JsonSerializer.Deserialize<List<TdxPerson>>(body, JsonOptions);
        var uid = people?.FirstOrDefault()?.Uid;
        if (string.IsNullOrWhiteSpace(uid))
        {
            throw new TdxTicketException($"TDX people lookup for '{requesterEmail}' returned no match.");
        }

        return uid;
    }

    private static string? JoinOrNull(IEnumerable<string>? values)
    {
        var list = values?.ToList();
        return list is null || list.Count == 0 ? null : string.Join(", ", list);
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private class TdxPerson
    {
        [JsonPropertyName("UID")]
        public string? Uid { get; set; }
    }
}
