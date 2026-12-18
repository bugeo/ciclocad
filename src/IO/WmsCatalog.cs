namespace CicloCAD.IO;

/// <summary>
/// Servizi WMS tematici già pronti (pulsante «WMS»): catasto, carte tecniche e database topografici delle Regioni.
/// Gli indirizzi vengono dai metadati pubblicati dalle Regioni sul geoportale INSPIRE.
/// </summary>
public static class WmsCatalog
{
    static readonly double[] Lom = { 44.67, 46.64, 8.49, 11.43 };
    static readonly double[] Pie = { 44.05, 46.47, 6.62, 9.22 };
    static readonly double[] Er = { 43.73, 45.14, 9.19, 12.76 };
    static readonly double[] Tos = { 42.23, 44.48, 9.68, 12.38 };
    static readonly double[] Ven = { 44.79, 46.68, 10.62, 13.10 };

    static OrthoSource S(string id, string region, string name, string url, string credit, double[]? area, string? hint = null) => new()
    {
        Id = id, Region = region, Name = name, Url = url, Credit = credit, Area = area, LayerHint = hint, Builtin = true, Overlay = true,
    };

    public static List<OrthoSource> Builtins() => new()
    {
        S("ita-catasto", "Italia", "Catasto – particelle e fabbricati", "https://wms.cartografia.agenziaentrate.gov.it/inspire/wms/ows01.php",
          "Cartografia catastale © Agenzia delle Entrate (CC BY 4.0)", null, "CadastralParcel"),

        S("lom-catasto", "Lombardia", "Mappe catastali", "https://www.cartografia.servizirl.it/arcgis/services/catasto/catastoRL/MapServer/WMSServer",
          "Mappe catastali – Regione Lombardia", Lom),
        S("lom-rigenerazione", "Lombardia", "Ambiti di rigenerazione (l.r. 12/2005)", "https://www.cartografia.servizirl.it/arcgish/services/ambiente/AreeDismesse_read/MapServer/WMSServer",
          "Ambiti di rigenerazione – Regione Lombardia", Lom),
        S("lom-natura2000", "Lombardia", "Rete Natura 2000", "https://www.cartografia.servizirl.it/arcgis2/services/ambiente/Rete_Natura_2000/MapServer/WMSServer",
          "Rete Natura 2000 – Regione Lombardia", Lom),

        S("pie-viab", "Piemonte", "BDTRE – viabilità e indirizzi", "https://geomap.reteunitaria.piemonte.it/ws/taims/rp-01/taimswms/bdtre_viab",
          "BDTRE – Regione Piemonte", Pie),
        S("pie-base", "Piemonte", "Base cartografica BDTRE 1:10.000", "https://geomap.reteunitaria.piemonte.it/mapproxy/service",
          "BDTRE – Regione Piemonte", Pie, "basecarto10bn"),

        S("er-ctr", "Emilia-Romagna", "Carta tecnica (DBTR, multiscala)", "https://servizigis.regione.emilia-romagna.it/wms/dbtr_ctrmultiscala",
          "DBTR – Regione Emilia-Romagna", Er),
        S("er-dbtr", "Emilia-Romagna", "DBTR – classi del database topografico", "https://servizigis.regione.emilia-romagna.it/wms/dbtr",
          "DBTR – Regione Emilia-Romagna", Er, "ciclabil"),

        S("tos-ctr", "Toscana", "Carta tecnica regionale", "https://www502.regione.toscana.it/wmsraster/com.rt.wms.RTmap/wms?map=wmsctr",
          "CTR – Regione Toscana", Tos, "10k"),

        S("ven-idt", "Veneto", "Servizi IDT (CTRN, itinerari ciclabili…)", "https://idt2-geoserver.regione.veneto.it/geoserver/wms",
          "IDT – Regione del Veneto", Ven, "itinerari"),
    };
}
