using Dapper;
using Microsoft.Data.SqlClient;
using OneGoalDiscover_Backend_Payments.Exceptions;
using OneGoalDiscover_Helpers.Licensing;
using OneGoalDiscover_Models.DTOs.Licensing;
using OneGoalDiscover_Models.DTOs.Payments;
using OneGoalDiscover_Models.Enums;
using OneGoalDiscover_Models.Models.System.Licensing;
using OneGoalDiscover_Models.Validations;
using OneGoalDiscover_Utilities.System.Database.Interfaces;

namespace OneGoalDiscover_Backend_Payments.Services.Licensing;

// Renovación por sucursal. El servicio de Licensing REEMPLAZA el contrato completo, así que todo lo que no cambia con el pago
// (módulos, catálogos y demás topes) se reenvía tal como está en la licencia local.
public class BranchRenewalService(IDatabaseConnectionUtility db, ILicenseProvider licenseProvider) : IBranchRenewalService
{
    private const string ContractTypeReason = "No es posible renovar la licencia por su tipo de contrato. Contacta a ventas.";
    private const int MaxNameLength = 200;
    private const int MaxGraceDays = 90;

    public async Task<BranchRenewalContext> GetContextAsync(int idCompany, int idBranch)
    {
        var info = new RenovacionContextoDTO { IdCompany = idCompany, IdBranch = idBranch };
        await ReadNamesAsync(info);

        LicenseModel? license = await licenseProvider.GetLicenseAsync();
        if (license is null)
            return Blocked(info, "No fue posible leer la licencia de la instalación. Contacta a soporte.");

        // Contrato general de la instalación: el servicio de renovación solo admite contrato por sucursal
        if (license.Terms is not null)
            return Blocked(info, ContractTypeReason);

        ClientLicenseModel? company = license.ClientLicenses.FirstOrDefault(c => c.CompanyId == idCompany);
        if (company is null)
            return Blocked(info, "Tu empresa no está incluida en la licencia. Contacta a ventas.");

        // La consolidadora lleva su contrato a nivel empresa
        if (company.IsConsolidating)
            return Blocked(info, ContractTypeReason);

        if (idBranch <= 0)
            return Blocked(info, "No se identificó la sucursal con la que iniciaste sesión. Vuelve a iniciar sesión.");

        BranchLicenseModel? branch = company.Branches.FirstOrDefault(b => b.BranchId == idBranch);
        if (branch?.Terms is null)
            return Blocked(info, "La sucursal no está incluida en la licencia. Contacta a ventas.");

        if (info.BranchName.Length == 0)
            info.BranchName = branch.BranchName;
        info.ExpiresAt = DateTime.SpecifyKind(branch.Terms.ExpiresAt, DateTimeKind.Utc);
        info.ContractedAdmins = branch.Terms.MaxUsers;
        info.ContractedEmployees = branch.Terms.MaxEmployeeUsers;

        if (branch.Terms.Status != LicenseStatusEnum.ACTIVE)
            return Blocked(info, "La licencia de la sucursal está suspendida o cancelada. Contacta a soporte.");

        info.CanRenew = true;
        return new BranchRenewalContext(info, license, company, branch);
    }

    public void EnsureUsersFit(BranchRenewalContext context, int empAdm, int empTotal)
    {
        (LicenseModel license, ClientLicenseModel company, BranchLicenseModel branch) = Require(context);
        var contract = BuildContract(branch.Terms!, empAdm, empTotal);

        Check("administradores", contract.MaxUsers, l => l.MaxUsers);
        Check("colaboradores", contract.MaxEmployeeUsers, l => l.MaxEmployeeUsers);
        Check("usuarios en total", contract.MaxTotalUsers, l => l.MaxTotalUsers);

        // Mismas reglas del portal de licencias: lo que suman las sucursales no rebasa a su empresa, ni las empresas a la instalación
        void Check(string label, int? newValue, Func<IUserLimits, int?> field)
        {
            int BranchSum(ClientLicenseModel owner) => owner.Branches.Sum(b =>
                owner.CompanyId == company.CompanyId && b.BranchId == branch.BranchId
                    ? newValue ?? 0
                    : b.Terms is null ? 0 : field(b.Terms) ?? 0);

            if (company.UserLimits is { } companyLimits && field(companyLimits) is { } companyCap && BranchSum(company) > companyCap)
                throw new PaymentValidationException(
                    $"La licencia permite como máximo {companyCap} {label} para tu empresa. Elige una cantidad menor o contacta a ventas.");

            if (license.UserLimits is not { } rootLimits || field(rootLimits) is not { } rootCap)
                return;

            int used = license.ClientLicenses.Sum(c =>
            {
                IUserLimits? own = c.IsConsolidating ? c.Terms : c.UserLimits;
                return (own is null ? null : field(own)) ?? (c.IsConsolidating ? 0 : BranchSum(c));
            });

            if (used > rootCap)
                throw new PaymentValidationException(
                    $"La licencia permite como máximo {rootCap} {label} en la instalación. Elige una cantidad menor o contacta a ventas.");
        }
    }

    public ExternalBranchCreateRequestDTO BuildRequest(
        BranchRenewalContext context, Guid installationId, DateTime expiresAtUtc, int empAdm, int empTotal, int graceDays, string rfc)
    {
        (_, ClientLicenseModel company, BranchLicenseModel branch) = Require(context);
        LicenseTermsModel terms = branch.Terms!;

        ExternalBranchContractDTO contract = BuildContract(terms, empAdm, empTotal);
        contract.StartsAt = DateTime.SpecifyKind(terms.StartsAt.Year < 2000 ? DateTime.UtcNow : terms.StartsAt, DateTimeKind.Utc);
        contract.ExpiresAt = DateTime.SpecifyKind(expiresAtUtc, DateTimeKind.Utc);
        contract.GraceDays = Math.Clamp(graceDays, 0, MaxGraceDays);

        return new ExternalBranchCreateRequestDTO
        {
            InstallationId = installationId,
            IdCMP          = company.CompanyId,
            IdBranch       = branch.BranchId,
            IsTrialLicense = false,
            BranchName     = Limit(context.Info.BranchName),
            Customer       = new ExternalBranchCustomerDTO { Name = Limit(context.Info.CompanyName), Rfc = rfc },
            Contract       = contract,
            // Al pagar, un módulo con vencimiento propio (de prueba) pasa a vencer con el contrato
            Modules        = branch.Modules.Select(m => new ExternalBranchModuleDTO { ModuleId = m.ModuleId, ExpiresAt = null }).ToList()
        };
    }

    // Contrato con la cantidad contratada: administradores -> MaxUsers, el resto -> MaxEmployeeUsers. Lo demás se conserva.
    private static ExternalBranchContractDTO BuildContract(LicenseTermsModel terms, int empAdm, int empTotal)
    {
        int employees = empTotal - empAdm;
        int others = (terms.MaxCustomerUsers ?? 0) + (terms.MaxProviderUsers ?? 0)
                   + (terms.MaxKioskUsers ?? 0) + (terms.MaxLimitedEmployeeUsers ?? 0);

        // El tope total, si existe, se ajusta a lo contratado respetando el margen que tuviera (el reenvío da el mismo resultado)
        int? total = null;
        if (terms.MaxTotalUsers is { } currentTotal)
        {
            int headroom = terms.MaxUsers is { } users && terms.MaxEmployeeUsers is { } staff
                ? Math.Max(currentTotal - users - staff - others, 0)
                : 0;
            total = empAdm + employees + others + headroom;
        }

        return new ExternalBranchContractDTO
        {
            MaxTotalUsers           = total,
            MaxUsers                = empAdm,
            MaxEmployeeUsers        = employees,
            MaxCustomerUsers        = terms.MaxCustomerUsers,
            MaxProviderUsers        = terms.MaxProviderUsers,
            MaxKioskUsers           = terms.MaxKioskUsers,
            MaxLimitedEmployeeUsers = terms.MaxLimitedEmployeeUsers,
            MaxActiveSessions       = terms.MaxActiveSessions,
            CatalogLimits           = terms.CatalogLimits
                .Select(c => new ExternalBranchCatalogLimitDTO { CatalogId = c.CatalogId, MaxRecords = c.MaxRecords })
                .ToList()
        };
    }

    // Razón social y RFC de la empresa, y nombre de la sucursal (BD consolidadora)
    private async Task ReadNamesAsync(RenovacionContextoDTO info)
    {
        await using var conn = new SqlConnection(db.getConnectionStringBuilder(useConsolidationDatabase: true).ConnectionString);

        var row = await conn.QueryFirstOrDefaultAsync<(string? CompanyName, string? Rfc, string? BranchName)>(
            @"SELECT COALESCE(NULLIF(RTRIM(raz_soc), ''), RTRIM(Nombre)),
                     RTRIM(rfc),
                     (SELECT RTRIM(nom) FROM dbo.mcp_suc WHERE id_suc = @IdBranch)
                FROM dbo.cfg_empresa WHERE id_cmp = @IdCompany",
            new { info.IdCompany, info.IdBranch });

        info.CompanyName = row.CompanyName ?? string.Empty;
        info.BranchName = row.BranchName ?? string.Empty;
        info.Rfc = RfcFormat.IsValid(row.Rfc) ? RfcFormat.Normalize(row.Rfc) : string.Empty;
    }

    private static BranchRenewalContext Blocked(RenovacionContextoDTO info, string reason)
    {
        info.CanRenew = false;
        info.Reason = reason;
        return new BranchRenewalContext(info);
    }

    private static (LicenseModel, ClientLicenseModel, BranchLicenseModel) Require(BranchRenewalContext context) =>
        context is { License: { } license, Company: { } company, Branch: { Terms: not null } branch }
            ? (license, company, branch)
            : throw new PaymentValidationException(context.Info.Reason);

    private static string Limit(string value) => value.Length <= MaxNameLength ? value : value[..MaxNameLength];
}
