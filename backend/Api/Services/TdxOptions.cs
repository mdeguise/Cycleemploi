namespace TremblantLifecycle.Api.Services;

/// <summary>Username/Password deliberately left empty here — the real values live only in
/// appsettings.Production.json on the server (gitignored, never committed). AppId/FormId/AccountId/
/// ResponsibleGroupId/ResponsibleGroupName confirmed against the real TDX instance: FormID 1162 is
/// "Quick Incident" under AppID 278 ("OneIT"), AccountID 8811 is "Information Technology".
/// D365AccessFormId/D365AccessResponsibleGroupId/Name are for the separate "D365 - Access" form
/// (FormID 10799) — confirmed against real historical tickets on that form: newly-created tickets
/// land in ResponsibleGroupID 4078 ("ENT - FinApp Triage") before being triaged elsewhere.
/// HelpForm* fields build the "open the full form" fallback link inside the help modal — the
/// public TDX client-portal Incident form (a different host/domain than BaseUrl, which is the
/// TDWebApi REST endpoint), confirmed canonical by the user against a real example link they
/// generated from their own TDX session.
/// HelpTicket* fields drive the in-app French "Besoin d'aide?" form, which submits directly via
/// TDWebApi using the same FormID/AccountID as CreateTicketAsync ("Quick Incident") but its own
/// dedicated ResponsibleGroup. HelpTicketCategoryAttributeId (27979, "Category") and
/// HelpTicketCategoryChoiceId (96120, "Application/logiciel informatique / IT
/// Application/Software") were found in TDAdmin under OneIT → Attributes → Category → Choices.
/// HelpTicketSubCategoryAttributeId (27980, "Sub-Category") and HelpTicketSubCategoryChoiceId
/// (96132, "Autre assistance applicative/logicielle / Other Application/Software Support") were
/// found the same way under Attributes → Sub-Category → Choices — that attribute depends on
/// Category (dependency ID 9762) and is included on the Quick Incident form. HelpTicketPriorityId
/// (864, "Low") was found under OneIT → Shared Settings → Priorities. HelpTicketResponsibleGroupId
/// (4121, "TR - IT Software Dev") was found under OneIT → Users & Roles → Groups. All values
/// chosen by the user for this specific ticket type.</summary>
public class TdxOptions
{
    public string BaseUrl { get; set; } = "https://get.alterra.support/TDWebApi";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public int AppId { get; set; }
    public int FormId { get; set; }
    public int AccountId { get; set; }
    public int ResponsibleGroupId { get; set; }
    public string ResponsibleGroupName { get; set; } = "";
    public int D365AccessFormId { get; set; }
    public int D365AccessResponsibleGroupId { get; set; }

    /// <summary>OneIT ticket statuses (checked against /api/278/tickets/statuses on 2026-11-26): "On Hold" and "New".
    /// Used by a D365 ticket that waits for the employee's AD account, then gets released to FinApp.</summary>
    public int OnHoldStatusId { get; set; } = 2544;
    public int NewStatusId { get; set; } = 2538;
    public string D365AccessResponsibleGroupName { get; set; } = "";
    public string HelpFormBaseUrl { get; set; } = "https://us1.teamdynamix.com/tdapp/form/Incident";
    public int HelpFormResortId { get; set; }
    public int HelpFormCategoryId { get; set; }
    public int HelpFormServiceId { get; set; }
    public int HelpFormOfferingId { get; set; }
    public string HelpFormCustomer { get; set; } = "";
    public string HelpFormItemId { get; set; } = "";
    public int HelpTicketCategoryAttributeId { get; set; }
    public int HelpTicketCategoryChoiceId { get; set; }
    public int HelpTicketSubCategoryAttributeId { get; set; }
    public int HelpTicketSubCategoryChoiceId { get; set; }
    public int HelpTicketPriorityId { get; set; }
    public int HelpTicketResponsibleGroupId { get; set; }
    public string HelpTicketResponsibleGroupName { get; set; } = "";
}
