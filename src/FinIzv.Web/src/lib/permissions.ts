/**
 * Identična imena permisija kao u FinIzv.Domain.Security.Permissions.
 * Frontend ih koristi isključivo za sakrivanje UI elemenata — nikad kao jedinu zaštitu.
 */
export const P = {
  TenantsAssignedRead: 'tenants.assigned.read',
  TenantsAssignedWrite: 'tenants.assigned.write',
  TenantsAllRead: 'tenants.all.read',
  TenantsAllWrite: 'tenants.all.write',

  PeriodsAssignedRead: 'periods.assigned.read',
  PeriodsAssignedLock: 'periods.assigned.lock',
  PeriodsAllUnlock: 'periods.all.unlock',

  ImportsAssignedRead: 'imports.assigned.read',
  ImportsAssignedWrite: 'imports.assigned.write',
  ImportsAllRead: 'imports.all.read',
  ImportsAllWrite: 'imports.all.write',

  PoliciesAssignedRead: 'policies.assigned.read',
  PoliciesAssignedWrite: 'policies.assigned.write',
  PoliciesAssignedApprove: 'policies.assigned.approve',

  SchemasAllRead: 'schemas.all.read',
  SchemasAllWrite: 'schemas.all.write',
  MappingsAssignedRead: 'mappings.assigned.read',
  MappingsAssignedWrite: 'mappings.assigned.write',
  MappingsAssignedApprove: 'mappings.assigned.approve',

  ReportsAssignedRead: 'reports.assigned.read',
  ReportsAssignedGenerate: 'reports.assigned.generate',
  ReportsAssignedApprove: 'reports.assigned.approve',
  ReportsAssignedExport: 'reports.assigned.export',

  AnalyticsAssignedQuery: 'analytics.assigned.query',
  AnalyticsAssignedSave: 'analytics.assigned.save',

  ControllingAssignedRead: 'controlling.assigned.read',
  ControllingAssignedWrite: 'controlling.assigned.write',
  BudgetsAssignedWrite: 'budgets.assigned.write',
  BudgetsAssignedApprove: 'budgets.assigned.approve',

  McpUse: 'mcp.use',
  McpTokensAllManage: 'mcp.tokens.all.manage',

  UsersAllManage: 'users.all.manage',
  RolesAllManage: 'roles.all.manage',
  AuditAllRead: 'audit.all.read',
} as const;

export type Permission = (typeof P)[keyof typeof P];

export function hasPermission(userPerms: readonly string[] | undefined, perm: Permission): boolean {
  return Boolean(userPerms?.includes(perm));
}

export function hasAnyPermission(userPerms: readonly string[] | undefined, perms: readonly Permission[]): boolean {
  if (!userPerms || perms.length === 0) return false;
  return perms.some((p) => userPerms.includes(p));
}
