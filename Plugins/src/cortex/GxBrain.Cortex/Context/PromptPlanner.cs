using System.Collections.Generic;

namespace GxBrain.Cortex.Context
{
    public static class PromptPlanner
    {
        public const string PlannerAgentType = "prompt-planner";

        public static string BuildPlannerPrompt(string userPrompt)
        {
            return
@"Analiza el siguiente pedido de un usuario que quiere modificar una base de conocimientos GeneXus.
Tu tarea es devolver un JSON estructurado que divida el pedido en fases y tareas atómicas.

REGLAS:
- Cada tarea debe ser UNA sola operación que un modelo pueda resolver en menos de 15 segundos.
- Divide al máximo: no agrupes 'crear objeto + agregar atributos' en una sola tarea.
- Si el pedido es ambiguo, establece ambiguous=true y devuelve la pregunta de aclaración.
- Si el pedido es simple (1 objeto, 1 operación), devuelve 1 fase con 1 tarea.
- Los nombres de objeto NO los verifiques contra la KB — es solo estructura, no validación.

FORMATO JSON EXACTO (sin markdown, sin explicación adicional):
{
  ""ambiguous"": false,
  ""ambiguityQuestion"": """",
  ""phases"": [
    {
      ""number"": 1,
      ""description"": ""Título corto de la fase"",
      ""tasks"": [
        {
          ""number"": 1,
          ""description"": ""Descripción de la tarea (verbo + objeto)"",
          ""action"": ""create_object|add_transaction_attribute|set_part_content|add_variable|add_event|add_rule|delete_object|get_context"",
          ""objectName"": ""NombreDelObjeto"",
          ""objectType"": ""Transaction|WebPanel|Procedure|SDT|etc""
        }
      ]
    }
  ]
}

Pedido del usuario:
""" + (userPrompt ?? string.Empty);
        }
    }
}
