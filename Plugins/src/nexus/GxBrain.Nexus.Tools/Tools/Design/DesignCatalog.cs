using System.Collections.Generic;
using System.Linq;

namespace GxBrain.Nexus.Tools.Tools.Design
{
    /// <summary>
    /// Catálogo de clases propias GxBrain para el DSO. FUENTE DE VERDAD única: la usan
    /// DesignSystemSource.BuildStyles (genera el Styles del DSO) y el manifiesto (describe_design).
    /// El cuerpo usa el lenguaje DSO (referencias $colors.primary, @include de Unanimo, etc.).
    /// </summary>
    public static class DesignCatalog
    {
        public static readonly List<GxbClassSpec> Specs = new List<GxbClassSpec>
        {
            new GxbClassSpec { Name="GxbButtonPrimary", ControlType="Button", Region="GxBrain Buttons",
                Role="Botón de acción primaria",
                Usage="En un control <action>, propiedad Class = GxbButtonPrimary",
                DsoBody="@include button-primary; background-color: $colors.primary; color: $colors.surface; border-radius: $radius.l; font-family: $fonts.primary-semibold;" },
            new GxbClassSpec { Name="GxbButtonSecondary", ControlType="Button", Region="GxBrain Buttons",
                Role="Botón secundario",
                Usage="En un <action>, Class = GxbButtonSecondary",
                DsoBody="@include button-secondary; background-color: $colors.secondary; border-radius: $radius.l;" },
            new GxbClassSpec { Name="GxbButtonDanger", ControlType="Button", Region="GxBrain Buttons",
                Role="Botón de acción peligrosa",
                Usage="En un <action>, Class = GxbButtonDanger",
                DsoBody="background-color: $colors.error-dark; color: $colors.surface; border-radius: $radius.l;" },
            new GxbClassSpec { Name="GxbToolbar", ControlType="Table", Region="GxBrain Containers",
                Role="Barra superior (toolbar) del master",
                Usage="En el <table> de la barra superior del master, Class = GxbToolbar",
                DsoBody="background-color: $colors.secondary; padding: $spacing.inset-m; box-shadow: $shadows.xs;" },
            new GxbClassSpec { Name="GxbBrand", ControlType="TextBlock", Region="GxBrain Text",
                Role="Marca/título en la toolbar",
                Usage="En el <textblock> de marca de la toolbar, Class = GxbBrand",
                DsoBody="font-family: $fonts.primary-bold; font-size: $fontSizes.l; color: $colors.on-secondary;" },
            new GxbClassSpec { Name="GxbCard", ControlType="Table", Region="GxBrain Containers",
                Role="Tarjeta/card contenedora",
                Usage="En un <table> contenedor, Class = GxbCard",
                DsoBody="background-color: $colors.surface; border-radius: $radius.xl; box-shadow: $shadows.s; padding: $spacing.inset-m; margin: $spacing.stack-l;" },
            new GxbClassSpec { Name="GxbPanel", ControlType="Table", Region="GxBrain Containers",
                Role="Panel contenedor",
                Usage="En un <table>, Class = GxbPanel",
                DsoBody="background-color: $colors.form-container-bg; border-radius: $radius.l; padding: $spacing.inset-m;" },
            new GxbClassSpec { Name="GxbTitle", ControlType="TextBlock", Region="GxBrain Text",
                Role="Título",
                Usage="En un <textblock>, Class = GxbTitle",
                DsoBody="font-family: $fonts.primary-bold; font-size: $fontSizes.xl; color: $colors.on-background;" },
            new GxbClassSpec { Name="GxbSubtitle", ControlType="TextBlock", Region="GxBrain Text",
                Role="Subtítulo",
                Usage="En un <textblock>, Class = GxbSubtitle",
                DsoBody="font-family: $fonts.primary-semibold; font-size: $fontSizes.l; color: $colors.on-background;" },
            new GxbClassSpec { Name="GxbCrumb", ControlType="TextBlock", Region="GxBrain Text",
                Role="Breadcrumb / texto tenue",
                Usage="En un <textblock> de breadcrumb, Class = GxbCrumb",
                DsoBody="font-family: $fonts.primary-regular; font-size: $fontSizes.xs; color: $colors.gray03;" },
            new GxbClassSpec { Name="GxbMetricIcon", ControlType="TextBlock", Region="GxBrain Text",
                Role="Icono de métrica (badge coloreado)",
                Usage="En el <textblock> de icono (GxFormat=HTML) de una card, Class = GxbMetricIcon",
                DsoBody="color: $colors.primary; font-size: $fontSizes.l; background-color: $colors.primary-hover-20; border-radius: $radius.xl; padding: $spacing.inset-s;" },
            new GxbClassSpec { Name="GxbMetricLabel", ControlType="TextBlock", Region="GxBrain Text",
                Role="Etiqueta de métrica (card)",
                Usage="En el <textblock> de etiqueta de una card métrica, Class = GxbMetricLabel",
                DsoBody="font-family: $fonts.primary-semibold; font-size: $fontSizes.xs; color: $colors.gray03; text-transform: uppercase;" },
            new GxbClassSpec { Name="GxbMetricValue", ControlType="TextBlock", Region="GxBrain Text",
                Role="Valor grande de métrica (card)",
                Usage="En el <textblock> del valor de una card métrica, Class = GxbMetricValue",
                DsoBody="font-family: $fonts.primary-bold; font-size: $fontSizes.xl; color: $colors.on-background;" },
            new GxbClassSpec { Name="GxbMetricDelta", ControlType="TextBlock", Region="GxBrain Text",
                Role="Variación (delta) de métrica",
                Usage="En el <textblock> de delta de una card métrica, Class = GxbMetricDelta",
                DsoBody="font-family: $fonts.primary-semibold; font-size: $fontSizes.xs; color: $colors.success-dark;" },
            new GxbClassSpec { Name="GxbTableHead", ControlType="TextBlock", Region="GxBrain Text",
                Role="Encabezado de columna de tabla",
                Usage="En el <textblock> de header de tabla, Class = GxbTableHead",
                DsoBody="font-family: $fonts.primary-semibold; font-size: $fontSizes.xs; color: $colors.gray03; text-transform: uppercase;" },
            new GxbClassSpec { Name="GxbCell", ControlType="TextBlock", Region="GxBrain Text",
                Role="Celda de tabla",
                Usage="En el <textblock> de celda de tabla, Class = GxbCell",
                DsoBody="font-family: $fonts.primary-regular; font-size: $fontSizes.s; color: $colors.on-background;" },
            new GxbClassSpec { Name="GxbTableRow", ControlType="Table", Region="GxBrain Containers",
                Role="Fila de tabla (separador inferior)",
                Usage="En el <table> de cada fila de la tabla, Class = GxbTableRow",
                DsoBody="padding: $spacing.inset-s; border-bottom: $borders.extra-small solid $colors.gray01;" },
        };

        /// <summary>Clases para el manifiesto (preview = cuerpo DSO real).</summary>
        public static List<DesignClassInfo> BuildClasses()
        {
            return Specs.Select(s => new DesignClassInfo
            {
                Name = s.Name, ControlType = s.ControlType, Role = s.Role, Usage = s.Usage,
                CssPreview = $".{s.Name} {{ {s.DsoBody} }}"
            }).ToList();
        }
    }
}
