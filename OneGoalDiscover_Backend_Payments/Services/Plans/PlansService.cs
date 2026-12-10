using Dapper;
using Microsoft.Data.SqlClient;
using OneGoalDiscover_Backend_Payments.Exceptions;
using OneGoalDiscover_Helpers.System;
using OneGoalDiscover_Models.DTOs.Payments;
using OneGoalDiscover_Utilities.System.Database.Interfaces;
using System.Data;
using System.Text.Json;

namespace OneGoalDiscover_Backend_Payments.Services.Plans;

public class PlansService(IDatabaseConnectionUtility db, IConfiguration configuration) : IPlansService
{
    private readonly DatabaseHelper _dbHelper = new(db);

    // ── Conexión a DB consolidada ────────────────────────────────────────────────

    private async Task<SqlConnection> GetConsolidatedConnAsync(string cfg)
    {
        await _dbHelper.configureConnections(configuration["CFGsPath"]!, cfg);
        return new SqlConnection(db.getConnectionStringBuilder(useConsolidationDatabase: true).ConnectionString);
    }

    // ── Público ──────────────────────────────────────────────────────────────────

    public async Task<List<PlanDTO>> GetActivePlansAsync(string cfg, short idCompany, CancellationToken ct = default)
    {
        await using var conn = await GetConsolidatedConnAsync(cfg);

        using var multi = await conn.QueryMultipleAsync(
            "dsv.pDSV_LIC_PlanListar", commandType: CommandType.StoredProcedure);

        var planRows   = (await multi.ReadAsync<PlanRow>()).ToList();
        var tarifaRows = (await multi.ReadAsync<TarifaRow>()).ToList();
        var promoRows  = (await multi.ReadAsync<PromoRow>()).ToList();

        // Tarifas son globales → misma lista para todos los planes
        var tarifas = tarifaRows.Select(t => new TarifaPlanDTO
        {
            IdTarifa     = t.id_tarifa,
            MinEmp       = t.min_emp,
            MaxEmp       = t.max_emp,
            PrecioAdmMes = t.precio_adm_mes,
            PrecioEmpMes = t.precio_emp_mes
        }).ToList();

        return planRows.Select(p => new PlanDTO
        {
            IdPlan        = p.id_plan,
            Nombre        = p.nombre,
            Descripcion   = p.descripcion ?? string.Empty,
            DuracionMeses = p.duracion_meses,
            RibbonTexto   = p.ribbon_texto,
            RibbonColor   = p.ribbon_color,
            FeaturesJson  = p.features_json,
            OrdenDisplay  = p.orden_display,
            Tarifas       = tarifas,
            Promocion = promoRows.FirstOrDefault(pr => pr.id_plan == p.id_plan) is { } pr
                ? new PromocionDTO
                {
                    IdPromo      = pr.id_promo,
                    Etiqueta     = pr.etiqueta,
                    MesesGratis  = pr.meses_gratis,
                    PctDescuento = pr.pct_descuento,
                    VigenciaIni  = pr.vigencia_ini,
                    VigenciaFin  = pr.vigencia_fin
                }
                : null
        }).ToList();
    }

    // ── Admin — Planes ───────────────────────────────────────────────────────────

    public async Task<List<PlanAdminDTO>> GetAllPlansAdminAsync(string cfg, CancellationToken ct = default)
    {
        await using var conn = await GetConsolidatedConnAsync(cfg);
        var rows = await conn.QueryAsync<PlanAdminRow>(
            "dsv.pDSV_LIC_PlanListarAdmin", commandType: CommandType.StoredProcedure);
        return rows.Select(MapPlanAdmin).ToList();
    }

    public async Task<PlanAdminDTO?> GetPlanAsync(string cfg, int idPlan, CancellationToken ct = default)
    {
        await using var conn = await GetConsolidatedConnAsync(cfg);
        using var multi = await conn.QueryMultipleAsync(
            "dsv.pDSV_LIC_PlanObtener",
            new { id_plan = idPlan },
            commandType: CommandType.StoredProcedure);

        var planRow = await multi.ReadFirstOrDefaultAsync<PlanAdminRow>();
        if (planRow == null) return null;

        var promoRows = (await multi.ReadAsync<PromoAdminRow>()).ToList();
        var plan = MapPlanAdmin(planRow);
        plan.Promociones = promoRows.Select(MapPromoAdmin).ToList();
        return plan;
    }

    public async Task<int> SavePlanAsync(string cfg, PlanSaveDTO dto, CancellationToken ct = default)
    {
        await using var conn = await GetConsolidatedConnAsync(cfg);
        var result = await conn.ExecuteScalarAsync<int>(
            "dsv.pDSV_LIC_PlanGuardar",
            new
            {
                id_plan             = dto.IdPlan,
                nombre              = dto.Nombre,
                descripcion         = dto.Descripcion,
                duracion_meses      = dto.DuracionMeses,
                ribbon_texto        = dto.RibbonTexto,
                ribbon_color        = dto.RibbonColor,
                features_json       = dto.FeaturesJson,
                orden_display       = dto.OrdenDisplay,
                activo              = dto.Activo,
                grace_days          = dto.GraceDays,
                max_active_sessions = dto.MaxActiveSessions
            },
            commandType: CommandType.StoredProcedure);
        return result;
    }

    // ── Admin — Tarifas ──────────────────────────────────────────────────────────

    public async Task<List<TarifaBulkDTO>> GetTarifasAsync(string cfg, CancellationToken ct = default)
    {
        await using var conn = await GetConsolidatedConnAsync(cfg);
        var rows = await conn.QueryAsync<TarifaRow>(
            "dsv.pDSV_LIC_TarifaListar", commandType: CommandType.StoredProcedure);
        return rows.Select(t => new TarifaBulkDTO
        {
            MinEmp       = t.min_emp,
            MaxEmp       = t.max_emp,
            PrecioAdmMes = t.precio_adm_mes,
            PrecioEmpMes = t.precio_emp_mes
        }).ToList();
    }

    public async Task BulkReplaceTarifasAsync(string cfg, List<TarifaBulkDTO> tarifas, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(tarifas.Select(t => new
        {
            min_emp        = t.MinEmp,
            max_emp        = (object?)t.MaxEmp,
            precio_adm_mes = t.PrecioAdmMes,
            precio_emp_mes = t.PrecioEmpMes
        }));

        await using var conn = await GetConsolidatedConnAsync(cfg);
        await conn.ExecuteAsync(
            "dsv.pDSV_LIC_TarifaBulkReplace",
            new { json },
            commandType: CommandType.StoredProcedure);
    }

    public async Task DeletePlanAsync(string cfg, int idPlan, CancellationToken ct = default)
    {
        await using var conn = await GetConsolidatedConnAsync(cfg);
        try
        {
            await conn.ExecuteAsync(
                "dsv.pDSV_LIC_PlanEliminar",
                new { id_plan = idPlan },
                commandType: CommandType.StoredProcedure);
        }
        catch (SqlException ex) when (ex.Number == 50004)   // regla de negocio: el plan tiene pagos
        {
            throw new PaymentValidationException(ex.Message);
        }
    }

    // ── Admin — Promociones ──────────────────────────────────────────────────────

    public async Task<int> SavePromocionAsync(string cfg, PromocionSaveDTO dto, CancellationToken ct = default)
    {
        await using var conn = await GetConsolidatedConnAsync(cfg);

        // Solo se aplica una promoción por plan: no se permiten activas con vigencias cruzadas
        if (dto.Activa)
        {
            string? overlapped = await conn.QueryFirstOrDefaultAsync<string>(
                @"SELECT TOP 1 etiqueta FROM dsv.tDSV_LIC_Promociones
                   WHERE id_plan = @IdPlan AND id_promo <> @IdPromo AND activa = 1
                     AND CAST(vigencia_ini AS DATE) <= CAST(@VigenciaFin AS DATE)
                     AND CAST(vigencia_fin AS DATE) >= CAST(@VigenciaIni AS DATE)",
                new { dto.IdPlan, dto.IdPromo, dto.VigenciaIni, dto.VigenciaFin });

            if (overlapped is not null)
                throw new PaymentValidationException($"Las fechas se cruzan con la promoción activa «{overlapped}».");
        }

        return await conn.ExecuteScalarAsync<int>(
            "dsv.pDSV_LIC_PromocionGuardar",
            new
            {
                id_promo      = dto.IdPromo,
                id_plan       = dto.IdPlan,
                etiqueta      = dto.Etiqueta,
                meses_gratis  = dto.MesesGratis,
                pct_descuento = dto.PctDescuento,
                vigencia_ini  = dto.VigenciaIni,
                vigencia_fin  = dto.VigenciaFin,
                activa        = dto.Activa
            },
            commandType: CommandType.StoredProcedure);
    }

    public async Task DeletePromocionAsync(string cfg, int idPromo, CancellationToken ct = default)
    {
        await using var conn = await GetConsolidatedConnAsync(cfg);
        await conn.ExecuteAsync(
            "dsv.pDSV_LIC_PromocionEliminar",
            new { id_promo = idPromo },
            commandType: CommandType.StoredProcedure);
    }

    // ── Mappers ──────────────────────────────────────────────────────────────────

    private static PlanAdminDTO MapPlanAdmin(PlanAdminRow r) => new()
    {
        IdPlan             = r.id_plan,
        Nombre             = r.nombre,
        Descripcion        = r.descripcion ?? string.Empty,
        DuracionMeses      = r.duracion_meses,
        RibbonTexto        = r.ribbon_texto,
        RibbonColor        = r.ribbon_color,
        FeaturesJson       = r.features_json,
        OrdenDisplay       = r.orden_display,
        Activo             = r.activo,
        GraceDays          = r.grace_days,
        MaxActiveSessions  = r.max_active_sessions,
        CreatedAt          = r.created_at,
        PromosActivas      = r.promos_activas
    };

    private static PromocionAdminDTO MapPromoAdmin(PromoAdminRow r) => new()
    {
        IdPromo      = r.id_promo,
        IdPlan       = r.id_plan,
        Etiqueta     = r.etiqueta,
        MesesGratis  = r.meses_gratis,
        PctDescuento = r.pct_descuento,
        VigenciaIni  = r.vigencia_ini,
        VigenciaFin  = r.vigencia_fin,
        Activa       = r.activa
    };

    // ── Row types ────────────────────────────────────────────────────────────────

    private class PlanRow
    {
        public int     id_plan        { get; set; }
        public string  nombre         { get; set; } = string.Empty;
        public string? descripcion    { get; set; }
        public int     duracion_meses { get; set; }
        public string? ribbon_texto   { get; set; }
        public string? ribbon_color   { get; set; }
        public string? features_json  { get; set; }
        public int     orden_display  { get; set; }
    }

    private class TarifaRow
    {
        public int     id_tarifa      { get; set; }
        public int     min_emp        { get; set; }
        public int?    max_emp        { get; set; }
        public decimal precio_adm_mes { get; set; }
        public decimal precio_emp_mes { get; set; }
    }

    private class PromoRow
    {
        public int      id_promo       { get; set; }
        public int      id_plan        { get; set; }
        public string   etiqueta       { get; set; } = string.Empty;
        public int      meses_gratis   { get; set; }
        public decimal  pct_descuento  { get; set; }
        public DateTime vigencia_ini   { get; set; }
        public DateTime vigencia_fin   { get; set; }
    }

    private class PlanAdminRow
    {
        public int      id_plan             { get; set; }
        public string   nombre              { get; set; } = string.Empty;
        public string?  descripcion         { get; set; }
        public int      duracion_meses      { get; set; }
        public string?  ribbon_texto        { get; set; }
        public string?  ribbon_color        { get; set; }
        public string?  features_json       { get; set; }
        public int      orden_display       { get; set; }
        public bool     activo              { get; set; }
        public int      grace_days          { get; set; }
        public int?     max_active_sessions { get; set; }
        public DateTime created_at          { get; set; }
        public int      promos_activas      { get; set; }
    }

    private class PromoAdminRow
    {
        public int      id_promo       { get; set; }
        public int      id_plan        { get; set; }
        public string   etiqueta       { get; set; } = string.Empty;
        public int      meses_gratis   { get; set; }
        public decimal  pct_descuento  { get; set; }
        public DateTime vigencia_ini   { get; set; }
        public DateTime vigencia_fin   { get; set; }
        public bool     activa         { get; set; }
    }
}
