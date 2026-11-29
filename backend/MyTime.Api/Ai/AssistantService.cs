using MyTime.Api.Domain;
using MyTime.Api.Planning;

namespace MyTime.Api.Ai;

/// <summary>Usa la IA cuando responde y cae a la lógica propia cuando no.</summary>
public sealed class AssistantService(IAiGateway gateway, ILogger<AssistantService> logger)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(25);
    // Interpretar una lista larga (por ejemplo, todo un periodo académico) toma más tiempo.
    private static readonly TimeSpan InterpretTimeout = TimeSpan.FromSeconds(60);

    public bool AiEnabled => gateway.IsConfigured;

    public async Task<(IReadOnlyList<InterpretedItem> Items, AiSource Source)> InterpretAsync(
        string text, DateTime nowUtc, TimeZoneInfo zone, IReadOnlyList<string> categories, CancellationToken ct)
    {
        if (gateway.IsConfigured)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(InterpretTimeout);
                var items = await gateway.InterpretAsync(text, nowUtc, zone, categories, cts.Token);
                if (items.Count > 0) return (items, AiSource.Ai);
                logger.LogWarning("El modelo no devolvió elementos; se usa el intérprete por reglas.");
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                // No se registra el texto del usuario: puede contener datos personales.
                logger.LogWarning("Falló la interpretación con IA ({Type}); se usa el intérprete por reglas.", e.GetType().Name);
            }
        }

        return (RuleBasedInterpreter.Interpret(text, nowUtc, zone), AiSource.Rules);
    }

    public async Task<(string Summary, AiSource Source)> ExplainAsync(
        IReadOnlyList<PlannedBlock> blocks, int unscheduled, TimeZoneInfo zone, CancellationToken ct)
    {
        if (gateway.IsConfigured && blocks.Count > 0)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(Timeout);
                var lines = blocks
                    .Select(b => new PlanLine(b.Title, Zones.ToLocal(b.Start, zone), Zones.ToLocal(b.End, zone), b.Quadrant, b.AtRisk))
                    .ToList();
                var text = await gateway.ExplainPlanAsync(lines, cts.Token);
                if (!string.IsNullOrWhiteSpace(text)) return (text, AiSource.Ai);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Falló la explicación con IA ({Type}); se usa la plantilla.", e.GetType().Name);
            }
        }

        return (Template(blocks, unscheduled), AiSource.Rules);
    }

    public static string Template(IReadOnlyList<PlannedBlock> blocks, int unscheduled)
    {
        if (blocks.Count == 0)
            return unscheduled > 0
                ? "No encontré espacios libres en tu jornada para estas tareas. Revisa tu calendario o amplía el periodo."
                : "No tienes tareas pendientes por organizar.";

        var first = blocks.MinBy(b => b.Quadrant)!;
        var why = first.Quadrant switch
        {
            Quadrant.UrgentImportant => "porque es importante y vence pronto",
            Quadrant.Important => "porque es lo más importante que tienes",
            Quadrant.Urgent => "porque vence pronto",
            _ => "porque es lo primero en tu lista",
        };

        var text = $"Prioricé «{first.Title}» {why}, y ubiqué el resto en tus espacios libres respetando tus eventos y hábitos.";
        var late = blocks.Where(b => b.AtRisk).Select(b => b.Title).Distinct().ToList();
        if (late.Count > 0) text += $" Ojo: no alcanzas a terminar a tiempo {string.Join(", ", late.Select(t => $"«{t}»"))}.";
        if (unscheduled > 0) text += $" {unscheduled} tarea(s) no cupieron en este periodo.";
        return text;
    }
}
