import type { ApiClient } from './client';
import type { PositionHistoryDto,
  PositionOptionDto,
  AdAccountDto,
  AdminRequestDetailDto,
  AttachmentDto,
  AdminRequestListDto,
  TicketViewDto,
  AppUserDto,
  AppUserRole,
  CatalogsDto,
  CreateAppUserDto,
  RetryTicketResultDto,
  CreateD365SecurityRoleMappingDto,
  CreateHelpTicketDto,
  D365SecurityRoleMappingDto,
  D365UserSecurityRoleDto,
  DiscrepanciesDto,
  EmployeeDto,
  HelpTicketResultDto,
  HelpUrlDto,
  MeDto,
  RequestDto,
  SubmitRequestDto,
  TicketTemplateDto,
  UpdateTicketTemplateDto,
  D365ApproverDto,
  CreateD365ApproverDto,
  D365ViewerDto,
  CreateD365ViewerDto,
  D365AccessApprovalSummaryDto,
  D365AccessApprovalDetailDto,
  CancelD365AccessApprovalDto,
  RejectD365AccessApprovalDto,
  CompleteD365AccessApprovalDto,
  CompleteD365AccessApprovalResultDto,
  ConfirmStage2Dto,
  D365AdHocPrefillDto,
  IssueReportDto,
  IssueReportInput,
  IssueEditInput,
  IssueUpdateInput,
  IssueMessageDto,
} from './types';

export function createApi(client: ApiClient) {
  return {
    issues: {
      create: (dto: IssueReportInput) => client.post<IssueReportDto>('/api/issues', dto),
      edit: (id: number, dto: IssueEditInput) => client.put<IssueReportDto>(`/api/issues/${id}/edit`, dto),
      mine: () => client.get<IssueReportDto[]>('/api/issues/mine'),
      list: (status?: string) =>
        client.get<IssueReportDto[]>(`/api/issues${status ? `?status=${encodeURIComponent(status)}` : ''}`),
      openCount: () => client.get<{ count: number }>('/api/issues/open-count'),
      get: (id: number) => client.get<IssueReportDto>(`/api/issues/${id}`),
      update: (id: number, dto: IssueUpdateInput) => client.put<IssueReportDto>(`/api/issues/${id}`, dto),
      markdown: (id: number) => client.getText(`/api/issues/${id}/markdown`),
      messages: (id: number) => client.get<IssueMessageDto[]>(`/api/issues/${id}/messages`),
      postMessage: (id: number, body: string, notify: boolean) =>
        client.post<IssueMessageDto>(`/api/issues/${id}/messages`, { body, notify }),
      /** La réponse de la personne qui a signalé à un correctif livré : « C'est réglé » (fermé) ou « Ce n'est pas réglé ». */
      confirm: (id: number, regle: boolean, commentaire?: string) =>
        client.post<IssueReportDto>(`/api/issues/${id}/confirmation`, { regle, commentaire: commentaire ?? null }),
      imageUrl: (id: number, imageId: number) => client.url(`/api/issues/${id}/images/${imageId}`),
      fileUrl: (id: number, fileId: number) => client.url(`/api/issues/${id}/files/${fileId}`),
      exportUrl: (status?: string) =>
        client.url(`/api/issues/export${status ? `?status=${encodeURIComponent(status)}` : ''}`),
    },
    auth: {
      me: () => client.get<MeDto>('/api/auth/me'),
      helpUrl: () => client.get<HelpUrlDto>('/api/auth/help-url'),
      createHelpTicket: (dto: CreateHelpTicketDto) =>
        client.post<HelpTicketResultDto>('/api/auth/help-ticket', dto),
    },
    catalogs: {
      get: () => client.get<CatalogsDto>('/api/catalogs'),
    },
    employees: {
      search: (q: string, includeTerminated = false) =>
        client.get<EmployeeDto[]>(
          `/api/employees/search?q=${encodeURIComponent(q)}&includeTerminated=${includeTerminated}`
        ),
      getById: (workdayId: number) => client.get<EmployeeDto>(`/api/employees/${workdayId}`),
      positions: () => client.get<PositionOptionDto[]>('/api/employees/positions'),
      positionHistory: (workdayEmployeeId: string) =>
        client.get<PositionHistoryDto[]>(`/api/employees/${encodeURIComponent(workdayEmployeeId)}/position-history`),
    },
    requests: {
      /** Creates AND submits in one call — no partial-save state. See SubmitRequestDto. */
      submit: (dto: SubmitRequestDto) => client.post<RequestDto>('/api/requests', dto),
      get: (id: number) => client.get<RequestDto>(`/api/requests/${id}`),
      /** Follow-up call after submit — "Documents justificatifs" are never part of the atomic
       * submit itself. Best-effort on the server past the point the files are saved: see
       * RequestsController.UploadAttachments / NotifyAttachmentsUploadedAsync. */
      uploadAttachments: (id: number, files: File[]) => {
        const formData = new FormData();
        for (const file of files) formData.append('files', file);
        return client.postFiles<AttachmentDto[]>(`/api/requests/${id}/attachments`, formData);
      },
    },
    d365SecurityRoles: {
      list: () => client.get<D365SecurityRoleMappingDto[]>('/api/d365-security-roles'),
      catalog: () => client.get<string[]>('/api/d365-security-roles/catalog'),
      create: (dto: CreateD365SecurityRoleMappingDto) =>
        client.post<D365SecurityRoleMappingDto>('/api/d365-security-roles', dto),
      remove: (id: number) => client.delete<void>(`/api/d365-security-roles/${id}`),
    },
    d365UserSecurityRoles: {
      list: (unmatchedOnly: boolean) =>
        client.get<D365UserSecurityRoleDto[]>(`/api/d365-user-security-roles?unmatchedOnly=${unmatchedOnly}`),
      link: (id: number, employeeId: string) =>
        client.put<D365UserSecurityRoleDto>(`/api/d365-user-security-roles/${id}/link`, { employeeId }),
      remove: (id: number) => client.delete<void>(`/api/d365-user-security-roles/${id}`),
    },
    discrepancies: {
      get: () => client.get<DiscrepanciesDto>('/api/discrepancies'),
    },
    d365Approvers: {
      list: () => client.get<D365ApproverDto[]>('/api/d365-approvers'),
      adSearch: (q: string) =>
        client.get<AdAccountDto[]>(`/api/d365-approvers/ad-search?q=${encodeURIComponent(q)}`),
      add: (dto: CreateD365ApproverDto) => client.post<D365ApproverDto>('/api/d365-approvers', dto),
      remove: (id: number) => client.delete<void>(`/api/d365-approvers/${id}`),
    },
    d365Viewers: {
      list: () => client.get<D365ViewerDto[]>('/api/d365-viewers'),
      adSearch: (q: string) =>
        client.get<AdAccountDto[]>(`/api/d365-viewers/ad-search?q=${encodeURIComponent(q)}`),
      add: (dto: CreateD365ViewerDto) => client.post<D365ViewerDto>('/api/d365-viewers', dto),
      remove: (id: number) => client.delete<void>(`/api/d365-viewers/${id}`),
    },
    d365AccessApprovals: {
      list: () => client.get<D365AccessApprovalSummaryDto[]>('/api/d365-access-approvals'),
      detail: (requestId: number) =>
        client.get<D365AccessApprovalDetailDto>(`/api/d365-access-approvals/${requestId}`),
      complete: (requestId: number, dto: CompleteD365AccessApprovalDto) =>
        client.post<CompleteD365AccessApprovalResultDto>(`/api/d365-access-approvals/${requestId}/complete`, dto),
      confirmStage2: (requestId: number, dto: ConfirmStage2Dto = {}) =>
        client.post<CompleteD365AccessApprovalResultDto>(`/api/d365-access-approvals/${requestId}/confirm-stage2`, dto),
      reject: (requestId: number, dto: RejectD365AccessApprovalDto) =>
        client.post<void>(`/api/d365-access-approvals/${requestId}/reject`, dto),
      cancel: (requestId: number, dto: CancelD365AccessApprovalDto) =>
        client.post<void>(`/api/d365-access-approvals/${requestId}/cancel`, dto),
    },
    /** Same "adhoc/*" endpoints the standalone D365AccessRequest app uses — reused here by the
     * wizard's own "D365 et Dynaway" step (StepD365Dynaway), open to any authenticated employee. */
    d365AdHoc: {
      prefill: (workdayEmployeeId: string) =>
        client.get<D365AdHocPrefillDto>(`/api/d365-access-approvals/adhoc/prefill?workdayEmployeeId=${encodeURIComponent(workdayEmployeeId)}`),
      costCenters: () => client.get<string[]>('/api/d365-access-approvals/adhoc/cost-centers'),
      adSearch: (q: string) =>
        client.get<AdAccountDto[]>(`/api/d365-access-approvals/adhoc/ad-search?q=${encodeURIComponent(q)}`),
    },
    ticketTemplates: {
      list: () => client.get<TicketTemplateDto[]>('/api/ticket-templates'),
      update: (key: string, dto: UpdateTicketTemplateDto) =>
        client.put<TicketTemplateDto>(`/api/ticket-templates/${encodeURIComponent(key)}`, dto),
    },
    appUsers: {
      list: () => client.get<AppUserDto[]>('/api/app-users'),
      add: (dto: CreateAppUserDto) => client.post<AppUserDto>('/api/app-users', dto),
      remove: (id: number) => client.delete<void>(`/api/app-users/${id}`),
      updateRole: (id: number, role: AppUserRole) =>
        client.put<AppUserDto>(`/api/app-users/${id}/role`, { role }),
      adSearch: (q: string) =>
        client.get<AdAccountDto[]>(`/api/app-users/ad-search?q=${encodeURIComponent(q)}`),
    },

    adminRequests: {
      list: (params: {
        q?: string;
        status?: string;
        requestType?: string;
        onlyFailures?: boolean;
        page?: number;
        pageSize?: number;
      }) => {
        const qs = new URLSearchParams();
        if (params.q) qs.set('q', params.q);
        if (params.status) qs.set('status', params.status);
        if (params.requestType) qs.set('requestType', params.requestType);
        if (params.onlyFailures) qs.set('onlyFailures', 'true');
        if (params.page) qs.set('page', String(params.page));
        if (params.pageSize) qs.set('pageSize', String(params.pageSize));
        return client.get<AdminRequestListDto>(`/api/admin/requests?${qs.toString()}`);
      },
      detail: (id: number) => client.get<AdminRequestDetailDto>(`/api/admin/requests/${id}`),
      ticketView: (params: {
        q?: string;
        status?: string;
        requestType?: string;
        onlyFailures?: boolean;
        page?: number;
        pageSize?: number;
      }) => {
        const qs = new URLSearchParams();
        if (params.q) qs.set('q', params.q);
        if (params.status) qs.set('status', params.status);
        if (params.requestType) qs.set('requestType', params.requestType);
        if (params.onlyFailures) qs.set('onlyFailures', 'true');
        if (params.page) qs.set('page', String(params.page));
        if (params.pageSize) qs.set('pageSize', String(params.pageSize));
        return client.get<TicketViewDto>(`/api/admin/requests/ticket-view?${qs.toString()}`);
      },
      resendAvisArret: (requestId: number) =>
        client.post<RetryTicketResultDto>(`/api/admin/requests/${requestId}/resend-avis-arret`, {}),
      retryTicket: (requestId: number, ticketId: number) =>
        client.post<RetryTicketResultDto>(`/api/admin/requests/${requestId}/tickets/${ticketId}/retry`, {}),
    },
  };
}

export type Api = ReturnType<typeof createApi>;
