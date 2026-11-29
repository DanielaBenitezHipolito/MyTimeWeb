using MyTime.Api.Ai;
using MyTime.Api.Domain;
using MyTime.Api.Planning;

namespace MyTime.Tests;

public class InterpreterTests
{
    private static readonly TimeZoneInfo Bogota = TimeZoneInfo.FindSystemTimeZoneById("America/Bogota");
    // Domingo 8 nov 2026, 10:00 en Bogotá.
    private static readonly DateTime Now = new(2026, 11, 8, 15, 0, 0, DateTimeKind.Utc);

    private static DateTime Local(int month, int day, int hour, int minute = 0) =>
        new DateTime(2026, month, day, hour, minute, 0, DateTimeKind.Utc).AddHours(5);

    private static InterpretedItem One(string text) =>
        Assert.Single(RuleBasedInterpreter.Interpret(text, Now, Bogota));

    [Fact]
    public void Task_with_weekday_and_verb()
    {
        var item = One("tengo que entregar el taller de cálculo el viernes");
        Assert.Equal("task", item.Kind);
        Assert.Equal("Entregar el taller de cálculo", item.Title);
        Assert.Equal(Local(11, 13, 23, 59), item.DueUtc);
    }

    [Fact]
    public void Event_with_tomorrow_and_time()
    {
        var item = One("reunión de equipo mañana a las 3pm");
        Assert.Equal("event", item.Kind);
        Assert.Equal("Reunión de equipo", item.Title);
        Assert.Equal(Local(11, 9, 15), item.StartUtc);
    }

    [Fact]
    public void Morning_is_not_tomorrow()
    {
        var item = One("cita médica el martes a las 9 de la mañana");
        Assert.Equal("event", item.Kind);
        Assert.Equal(Local(11, 10, 9), item.StartUtc);
        Assert.Equal("Cita médica", item.Title);
    }

    [Theory]
    [InlineData("clase de inglés el lunes a las 9 de la noche", 21)]
    [InlineData("clase de inglés el lunes a las 3 de la tarde", 15)]
    [InlineData("clase de inglés el lunes a las 10", 10)]
    [InlineData("clase de inglés el lunes a las 16:00", 16)]
    public void Hours_of_the_day(string text, int hour) =>
        Assert.Equal(Local(11, 9, hour), One(text).StartUtc);

    [Theory]
    [InlineData("estudiar 2 horas", 120)]
    [InlineData("estudiar 1 hora y media", 90)]
    [InlineData("estudiar media hora", 30)]
    [InlineData("estudiar por 45 minutos", 45)]
    [InlineData("estudiar 1,5 horas", 90)]
    [InlineData("estudiar", 60)]
    public void Durations(string text, int minutes) => Assert.Equal(minutes, One(text).Minutes);

    [Theory]
    [InlineData("parcial de física el lunes", true)]
    [InlineData("pagar arriendo, urgente", true)]
    [InlineData("pagar arriendo urgente", true)]
    [InlineData("comprar leche", false)]
    public void Importance(string text, bool important) =>
        Assert.Equal(important, RuleBasedInterpreter.Interpret(text, Now, Bogota)[0].Important);

    [Fact]
    public void Dates_in_numeric_and_long_form()
    {
        Assert.Equal(Local(12, 15, 23, 59), One("informe final para el 15/12").DueUtc);
        Assert.Equal(Local(11, 20, 23, 59), One("informe final para el 20 de noviembre").DueUtc);
    }

    [Fact]
    public void Past_date_rolls_to_next_year()
    {
        var due = One("renovar seguro el 3 de febrero").DueUtc!.Value;
        Assert.Equal(2027, due.Year);
    }

    [Fact]
    public void Invalid_date_is_not_a_date()
    {
        var item = One("revisar 45/99");
        Assert.Null(item.DueUtc);
    }

    [Theory]
    [InlineData("entregar taller mañana, me toma 2 horas", 120)]
    [InlineData("entregar taller mañana, me toma unas 3 horas", 180)]
    [InlineData("entregar taller mañana, dura media hora", 30)]
    public void Comma_followed_by_duration_stays_in_the_same_item(string text, int minutes)
    {
        var item = One(text);
        Assert.Equal("Entregar taller", item.Title);
        Assert.Equal(minutes, item.Minutes);
    }

    [Fact]
    public void Splits_several_lines()
    {
        var items = RuleBasedInterpreter.Interpret("comprar leche\nllamar a mamá; estudiar inglés, lavar ropa", Now, Bogota);
        Assert.Equal(4, items.Count);
    }

    [Fact]
    public void Mapper_validates_model_output()
    {
        const string json = """
        {"items":[
          {"kind":"event","title":"Clase","dueLocal":null,"startLocal":"2026-11-10T18:00","durationMinutes":90,"important":false},
          {"kind":"event","title":"Sin hora","dueLocal":null,"startLocal":null,"durationMinutes":99999,"important":true},
          {"kind":"task","title":"  ","dueLocal":null,"startLocal":null,"durationMinutes":30,"important":false},
          {"kind":"task","title":"Fecha rota","dueLocal":"no-es-fecha","startLocal":null,"durationMinutes":30,"important":false}
        ]}
        """;

        var items = LlmOutputMapper.Map(json, Bogota);

        Assert.Equal(3, items.Count);
        Assert.Equal(Local(11, 10, 18), items[0].StartUtc);
        Assert.Equal("task", items[1].Kind);
        Assert.Equal(480, items[1].Minutes);
        Assert.Null(items[2].DueUtc);
    }

    [Theory]
    [InlineData("Primero van las tareas **UrgentImportant**.", "Primero van las tareas urgente e importante.")]
    [InlineData("Luego lo **Important**, y al final **Urgent** y **Neither**.", "Luego lo importante, y al final urgente y flexible.")]
    [InlineData("## Tu plan\nTexto con `código`.", "Tu plan\nTexto con código.")]
    [InlineData("Una explicación normal e importante.", "Una explicación normal e importante.")]
    public void Explanation_is_cleaned_of_markdown_and_internal_labels(string input, string expected) =>
        Assert.Equal(expected, LlmOutputMapper.CleanExplanation(input));

    [Fact]
    public void Template_warns_about_late_blocks()
    {
        var block = new PlannedBlock("1", "Informe", Now, Now.AddHours(1), Quadrant.UrgentImportant, true);
        var text = AssistantService.Template([block], 0);
        Assert.Contains("Informe", text);
        Assert.Contains("no alcanzas", text);
    }

    [Fact]
    public void Mapper_reads_category_and_opening_date()
    {
        const string json = """
        {"items":[
          {"kind":"task","title":"Test final","category":"  Fundamentos de   ciberseguridad ","dueLocal":"2026-12-13T23:59","startLocal":null,"availableLocal":"2026-11-30T00:00","durationMinutes":60,"important":true},
          {"kind":"task","title":"Cruzada","category":"","dueLocal":"2026-11-20T23:59","startLocal":null,"availableLocal":"2026-11-25T00:00","durationMinutes":60,"important":false}
        ]}
        """;

        var items = LlmOutputMapper.Map(json, Bogota);

        Assert.Equal("Fundamentos de ciberseguridad", items[0].Category);
        Assert.Equal(Local(11, 30, 0), items[0].AvailableUtc);
        Assert.Equal(Local(12, 13, 23, 59), items[0].DueUtc);
        Assert.Null(items[1].Category);
        Assert.Null(items[1].AvailableUtc); // abre después del cierre: se descarta
    }
}
