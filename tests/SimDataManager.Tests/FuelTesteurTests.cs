// Tests de non-régression de l'onglet Fuel ajoutés par l'agent testeur (02/12/2026).
// 24 : contrat site -> onglet -> outil autonome : la vraie sortie PHP de api_fuel_stats.php,
//      lue par l'onglet, doit donner les mêmes chiffres que skywings-fuel-planner (Python).
// 25 : cycle de vie réel dans SimAddon (TabControl, registerPage, fenêtre montrée, init, changement
//      d'onglet, événements venus d'un autre thread) : le site n'est appelé qu'à l'ouverture de l'onglet.
// Données fictives uniquement (types TST*).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FuelPlannerPlugin;
using SimAddonPlugin;

static class FuelTesteurTests
{
    static Action<bool, string> Check;

    public static void Run(Action<bool, string> check)
    {
        Check = check;
        PariteSitePythonTests();
        RunInSta(CycleDeVieOngletTests);
    }

    // Sortie réelle de fuel_stats_build_response() (simweb/includes/fonctions_fuel_stats.php, PHP 8.4,
    // lignes fictives au format PDO : nombres en texte, type NULL, "/" échappé, accents, apostrophe, entier sans décimale).
    internal const string PhpPayload = """
{"generated_at":"2026-12-02T22:00:00+00:00","units":{"fuel":"kg","distance":"NM"},"prix_kg":0.9137,"prix_litre":0.9137,"fleet_types":[{"id":3,"label":"TST Hélico H125","type":"Helico","nb_appareils":1,"nb_vols":6,"total_nm":856.8,"total_fuel_kg":1113.39,"total_hours":2.04,"conso_kg_per_nm":1.2994,"conso_kg_per_h":546},{"id":4,"label":"TST C172\/SP","type":"Monomoteur","nb_appareils":2,"nb_vols":9,"total_nm":1786.4,"total_fuel_kg":338.66,"total_hours":16.24,"conso_kg_per_nm":0.1896,"conso_kg_per_h":20.85},{"id":7,"label":"TST Twin O'tter","type":"","nb_appareils":0,"nb_vols":0,"total_nm":0,"total_fuel_kg":0,"total_hours":0,"conso_kg_per_nm":null,"conso_kg_per_h":null},{"id":9,"label":"TST A320","type":"Liner","nb_appareils":3,"nb_vols":5,"total_nm":621.2,"total_fuel_kg":3099.76,"total_hours":1.48,"conso_kg_per_nm":4.9897,"conso_kg_per_h":2096.79},{"id":11,"label":"TST DC-3","type":"Bimoteur","nb_appareils":1,"nb_vols":4,"total_nm":422.7,"total_fuel_kg":250.8,"total_hours":3.84,"conso_kg_per_nm":0.5933,"conso_kg_per_h":65.27}],"global":{"nb_vols":24,"total_fuel_kg":4802.61,"total_nm":3687.1,"total_hours":23.6,"conso_kg_per_nm":1.3025,"conso_kg_per_h":203.5}}
""";
    internal const string PhpPayloadSansPrix = """
{"generated_at":"2026-12-02T22:00:00+00:00","units":{"fuel":"kg","distance":"NM"},"prix_kg":null,"prix_litre":null,"fleet_types":[{"id":3,"label":"TST Hélico H125","type":"Helico","nb_appareils":1,"nb_vols":6,"total_nm":856.8,"total_fuel_kg":1113.39,"total_hours":2.04,"conso_kg_per_nm":1.2994,"conso_kg_per_h":546},{"id":4,"label":"TST C172\/SP","type":"Monomoteur","nb_appareils":2,"nb_vols":9,"total_nm":1786.4,"total_fuel_kg":338.66,"total_hours":16.24,"conso_kg_per_nm":0.1896,"conso_kg_per_h":20.85},{"id":7,"label":"TST Twin O'tter","type":"","nb_appareils":0,"nb_vols":0,"total_nm":0,"total_fuel_kg":0,"total_hours":0,"conso_kg_per_nm":null,"conso_kg_per_h":null},{"id":9,"label":"TST A320","type":"Liner","nb_appareils":3,"nb_vols":5,"total_nm":621.2,"total_fuel_kg":3099.76,"total_hours":1.48,"conso_kg_per_nm":4.9897,"conso_kg_per_h":2096.79},{"id":11,"label":"TST DC-3","type":"Bimoteur","nb_appareils":1,"nb_vols":4,"total_nm":422.7,"total_fuel_kg":250.8,"total_hours":3.84,"conso_kg_per_nm":0.5933,"conso_kg_per_h":65.27}],"global":{"nb_vols":24,"total_fuel_kg":4802.61,"total_nm":3687.1,"total_hours":23.6,"conso_kg_per_nm":1.3025,"conso_kg_per_h":203.5}}
""";

    // Résultats de skywings-fuel-planner (Python : normalize_payload, select_conso, fuel_needed, convert_result,
    // estimated_cost) sur ces deux réponses, figés le 02/12/2026 (script du testeur, données fictives).
    // source (P = avec prix, N = sans prix)|avion|distance NM|réserve min|unité|trajet|réserve|total|total arrondi|coût|moyenne flotte
    const string PythonCases = """
P|TST C172/SP|36.1|15|kg|6.8|5.2|12.1|13|11.06|0
P|TST Twin O'tter|109.3|60|kg|142.4|203.5|345.9|346|316.05|1
P|TST Inconnu|1994.8|452|kg|2598.2|1533.0|4131.3|4132|3774.77|1
P|TST Twin O'tter|1151.2|45|L|2082.5|211.94|2294.58|2295|1509.52|1
P|TST Twin O'tter|20.85|15|kg|27.2|50.9|78.0|78|71.27|1
P|TST Hélico H125|39.25|30|gal_imp|14.02|75.06|89.09|90|296.04|0
P|TST C172/SP|1187.1462787164799|187|gal_imp|68.77|19.86|88.63|89|265.06|0
P|TST DC-3|2088|30|L|1720.56|45.28|1765.83|1766|1161.68|0
P|TST DC-3|2159.3|234|gal_imp|391.39|77.78|469.18|470|1403.17|0
P|TST Twin O'tter|65.45|60|L|118.33|282.64|400.97|401|263.79|1
P|TST A320|42.949999999999996|0|kg|214.3|0.0|214.3|215|195.81|0
P|TST DC-3|7.45|45|gal_imp|1.34|14.97|16.31|17|48.79|0
P|TST C172/SP|689.3|30|gal_us|47.95|3.82|51.77|52|128.92|0
P|TST A320|1723.7554167207516|60|kg|8601.0|2096.8|10697.8|10698|9774.58|0
P||65.95|79|gal_imp|26.24|81.85|108.09|109|323.27|1
P|TST Twin O'tter|2572.0|0|L|4652.78|0.0|4652.78|4653|3060.89|1
P|TST Hélico H125|63.55|0|kg|82.6|0.0|82.6|83|75.47|0
P|TST DC-3|1193.535271553443|0|kg|708.1|0.0|708.1|709|646.99|0
P|TST Hélico H125|592|45|gal_us|254.0|135.22|389.22|390|1076.98|0
P||2087.1664728691076|60|kg|2718.5|203.5|2922.0|2922|2669.83|1
P|TST A320|1906|15|L|11888.0|655.25|12543.25|12544|9168.61|0
P|TST C172/SP|1850.8|295|L|487.36|142.36|629.72|630|414.27|0
P|TST Twin O'tter|27.75|30|kg|36.1|101.8|137.9|138|126.0|1
P|TST Inconnu|2351|378|kg|3062.2|1282.0|4344.2|4345|3969.3|1
P|TST A320|32.949999999999996|60|L|205.5|2621.0|2826.5|2827|2066.06|0
P|TST Twin O'tter|739.9020636339754|0|gal_us|353.59|0.0|353.59|354|880.53|1
P|TST C172/SP|2277|0|gal_us|158.39|0.0|158.39|159|394.44|0
P|TST Hélico H125|1177.6|204|gal_us|505.3|613.01|1118.31|1119|3094.34|0
P|TST Hélico H125|2016|451|kg|2619.6|4104.1|6723.7|6724|6143.44|0
P|TST Hélico H125|2141|15|L|3477.5|170.62|3648.12|3649|2666.63|0
P|TST C172/SP|71.25|0|gal_us|4.95|0.0|4.95|5|12.33|0
P|TST Inconnu|68.25|45|gal_us|32.62|55.99|88.61|89|220.66|1
P|TST Hélico H125|4.45|281|gal_us|1.92|844.39|846.31|847|2341.72|0
P|TST C172/SP|2138|30|gal_imp|123.85|3.18|127.03|128|379.92|0
P||120.5|30|gal_imp|47.97|31.1|79.04|80|236.37|1
P|TST Twin O'tter|1035|15|kg|1348.1|50.9|1399.0|1399|1278.27|1
P|TST C172/SP|867|30|kg|164.4|10.4|174.8|175|159.71|0
P|TST C172/SP|71.75|0|gal_us|4.99|0.0|4.99|5|12.43|0
P|TST DC-3|57.449999999999996|533|L|47.36|805.28|852.64|853|560.92|0
P|TST Hélico H125|1736|0|kg|2255.8|0.0|2255.8|2256|2061.12|0
P||1743.6|30|L|3154.17|141.39|3295.56|3296|2168.03|1
P|TST C172/SP|50.55|60|L|13.33|29.03|42.22|43|27.78|0
P|TST DC-3|1747.6|60|gal_imp|316.79|19.95|336.71|337|1006.99|0
P|TST Twin O'tter|12.25|45|L|22.22|211.94|234.17|235|154.05|1
P||66.25|487|gal_us|31.66|606.02|637.68|638|1588.01|1
P|TST DC-3|1993.0584437556008|30|L|1642.36|45.28|1687.64|1688|1110.24|0
P||72.95|60|gal_imp|29.02|62.17|91.2|92|272.74|1
P|TST Hélico H125|2133.8|30|gal_us|915.59|90.15|1005.74|1006|2782.86|0
P|TST Twin O'tter|40.25|0|gal_us|19.23|0.0|19.23|20|47.88|1
P|TST Twin O'tter|56.55|15|kg|73.7|50.9|124.5|125|113.76|1
P|TST C172/SP|1929|30|gal_imp|111.73|3.18|114.93|115|343.73|0
P|TST A320|5.75|15|kg|28.7|524.2|552.9|553|505.18|0
P||1842|30|gal_imp|732.99|31.1|764.09|765|2285.16|1
P|TST A320|2523|51|gal_us|4157.08|588.54|4745.62|4746|13131.06|0
P||1625.5|30|gal_us|776.81|37.35|814.16|815|2027.5|1
P|TST C172/SP|1784.1|30|kg|338.3|10.4|348.7|349|318.61|0
P|TST A320|2905.1|0|L|18119.5|0.0|18119.5|18120|13244.63|0
P|TST Twin O'tter|706.8263014770891|60|kg|920.6|203.5|1124.1|1125|1027.09|1
P||1727|60|kg|2249.4|203.5|2452.9|2453|2241.21|1
P||52|60|L|94.03|282.64|376.67|377|247.8|1
P|TST C172/SP|219.5|60|kg|41.6|20.9|62.5|63|57.11|0
P|TST Hélico H125|1188.6454206604888|30|kg|1544.5|273.0|1817.5|1818|1660.65|0
P|TST A320|842.9341518102143|0|L|5257.5|0.0|5257.5|5258|3843.02|0
P|TST DC-3|1617.1378256864734|15|gal_us|352.01|5.98|358.03|359|891.59|0
P|TST A320|1568|30|kg|7823.8|1048.4|8872.2|8873|8106.53|0
P||480|15|gal_us|229.39|18.68|248.06|249|617.75|1
P|TST C172/SP|33.55|45|kg|6.4|15.6|22.0|22|20.1|0
P|TST Inconnu|2777.504065781321|30|gal_imp|1105.25|31.1|1136.32|1137|3398.42|1
P|TST Hélico H125|2825.6483903213193|60|gal_us|1212.42|180.3|1392.72|1393|3853.62|0
P|TST Inconnu|1454.5096001223706|45|kg|1894.5|152.6|2047.1|2048|1870.44|1
P|TST Twin O'tter|69.55|0|L|125.83|0.0|125.83|126|82.78|1
P|TST DC-3|1058.5573003241905|0|gal_imp|191.86|0.0|191.86|192|573.8|0
P|TST A320|77.45|0|kg|386.5|0.0|386.5|387|353.15|0
P|TST A320|244|0|gal_us|402.04|0.0|402.04|403|1112.43|0
P|TST DC-3|2995|30|gal_us|651.95|11.96|663.95|664|1653.43|0
P||2621.7|45|kg|3414.8|152.6|3567.4|3568|3259.53|1
P|TST A320|1676.7293401102347|15|gal_us|2762.71|173.1|2935.81|2936|8123.34|0
P|TST DC-3|77.55|60|L|63.89|90.69|154.58|155|101.69|0
P|TST DC-3|687|30|gal_imp|124.53|9.96|134.49|135|402.21|0
P||1808.6|424|gal_us|864.32|527.65|1391.97|1392|3466.4|1
P|TST C172/SP|1038|45|gal_us|72.21|5.72|77.93|78|194.07|0
P|TST C172/SP|54.65|0|L|14.44|0.0|14.44|15|9.5|0
P|TST C172/SP|2769.2|15|kg|525.0|5.2|530.3|531|484.54|0
P|TST Hélico H125|1350.624993878309|45|L|2193.75|511.88|2705.62|2706|1977.7|0
P|TST C172/SP|242.9|15|L|64.03|7.22|71.25|72|46.87|0
P|TST Inconnu|2377.1552423327153|30|gal_us|1136.01|37.35|1173.36|1174|2922.01|1
P|TST Hélico H125|2482|15|gal_us|1064.98|45.07|1110.05|1111|3071.49|0
P|TST Hélico H125|9.950000000000001|30|kg|12.9|273.0|285.9|286|261.23|0
P|TST A320|2480|30|kg|12374.5|1048.4|13422.9|13423|12264.5|0
P||28.45|30|kg|37.1|101.8|138.8|139|126.82|1
P|TST Inconnu|1061.0|62|gal_us|507.06|77.16|584.19|585|1454.79|1
P|TST Twin O'tter|614.3693211137407|179|kg|800.2|607.1|1407.3|1408|1285.85|1
P|TST Twin O'tter|78.45|30|gal_imp|31.22|31.1|62.29|63|186.3|1
P|TST A320|27|568|kg|134.7|19849.6|19984.3|19985|18259.65|0
P|TST Hélico H125|2247|60|L|3649.75|682.5|4332.25|4333|3166.7|0
P||2075.9908992773785|30|kg|2704.0|101.8|2805.7|2806|2563.57|1
P|TST Inconnu|2306.9019596136272|60|kg|3004.7|203.5|3208.2|3209|2931.33|1
P|TST C172/SP|2370.674323610691|45|L|624.31|21.67|645.97|646|424.96|0
P|TST C172/SP|2379.3|191|kg|451.1|66.4|517.5|518|472.84|0
P|TST A320|260|45|gal_imp|356.71|432.4|789.11|790|2622.23|0
P|TST A320|438.4|45|L|2734.38|1965.75|4700.12|4701|3435.6|0
P|TST Twin O'tter|1287.8898589659138|0|gal_us|615.48|0.0|615.48|616|1532.73|1
P|TST Twin O'tter|1130.1525176869748|0|gal_imp|449.71|0.0|449.71|450|1344.97|1
P|TST Hélico H125|496|60|gal_us|212.82|180.3|393.12|394|1087.76|0
P|TST DC-3|2698|0|gal_us|587.31|0.0|587.31|588|1462.56|0
P|TST A320|26.25|15|gal_imp|36.02|144.13|180.15|181|598.66|0
P|TST Twin O'tter|3.05|45|kg|4.0|152.6|156.6|157|143.09|1
P|TST C172/SP|1400|0|kg|265.4|0.0|265.4|266|242.5|0
P||2.15|60|kg|2.8|203.5|206.3|207|188.5|1
P|TST DC-3|1343|216|kg|796.8|235.0|1031.8|1032|942.76|0
P|TST Hélico H125|1270|30|L|2062.75|341.25|2404.0|2404|1757.23|0
P|TST C172/SP|57.25|239|L|15.14|115.42|130.42|131|85.8|0
P|TST Inconnu|2616.095128189879|30|kg|3407.5|101.8|3509.2|3510|3206.36|1
P|TST A320|2804.2|379|gal_imp|3847.29|3641.78|7489.07|7490|24886.26|0
P|TST Hélico H125|2430.1|0|kg|3157.7|0.0|3157.7|3158|2885.19|0
P|TST A320|76.25|500|kg|380.5|17473.2|17853.7|17854|16312.93|0
P|TST C172/SP|2130.1|133|kg|403.9|46.2|450.1|451|411.26|0
P|TST A320|471.5|60|L|2940.75|2621.0|5561.75|5562|4065.42|0
P|TST Twin O'tter|57.25|60|gal_us|27.37|74.67|102.04|103|254.1|1
P|TST Twin O'tter|90|45|L|162.78|211.94|374.86|375|246.61|1
P||1485.201329200277|0|kg|1934.5|0.0|1934.5|1935|1767.55|1
P|TST Inconnu|2483.9|15|L|4493.47|70.69|4564.17|4565|3002.6|1
P|TST A320|1679.9924385602835|45|gal_us|2768.09|519.3|3287.39|3288|9096.16|0
P|TST A320|948.3|0|gal_us|1562.48|0.0|1562.48|1563|4323.35|0
P||62.75|0|kg|81.7|0.0|81.7|82|74.65|1
P|TST C172/SP|75.8|45|gal_imp|4.4|4.77|9.17|10|27.41|0
P|TST Hélico H125|1413|0|gal_us|606.31|0.0|606.31|607|1677.64|0
P||52.449999999999996|0|kg|68.3|0.0|68.3|69|62.41|1
P|TST Hélico H125|2.3|45|kg|3.0|409.5|412.5|413|376.9|0
P|TST Inconnu|31.45|161|kg|41.0|546.1|587.0|587|536.34|1
P|TST C172/SP|22.650000000000002|15|L|5.97|7.22|13.19|14|8.68|0
P|TST A320|88.14999999999999|60|kg|439.8|2096.8|2536.6|2537|2317.69|0
P|TST C172/SP|1431.4|0|gal_us|99.58|0.0|99.58|100|247.98|0
P|TST Hélico H125|155|15|gal_us|66.51|45.07|111.58|112|308.74|0
P|TST C172/SP|675.7|15|L|177.92|7.22|185.14|186|121.8|0
P|TST Hélico H125|89.85|0|L|146.0|0.0|146.0|146|106.72|0
P||2654.9312811294053|60|L|4802.78|282.64|5085.42|5086|3345.51|1
P|TST Inconnu|2443|15|kg|3182.0|50.9|3232.9|3233|2953.9|1
P|TST Hélico H125|74.45|30|kg|96.7|273.0|369.7|370|337.79|0
P|TST Hélico H125|2798|30|kg|3635.7|273.0|3908.7|3909|3571.38|0
P|TST Hélico H125|1401|15|gal_us|601.16|45.07|646.23|647|1788.11|0
P|TST Hélico H125|57.449999999999996|30|kg|74.7|273.0|347.7|348|317.69|0
P|TST Twin O'tter|30.45|0|kg|39.7|0.0|39.7|40|36.27|1
P|TST A320|1744.4103027541516|318|kg|8704.1|11113.0|19817.1|19818|18106.88|0
P|TST Hélico H125|20.05|45|gal_us|8.62|135.22|143.84|144|398.01|0
P|TST Inconnu|1290.2252323612338|30|kg|1680.5|101.8|1782.3|1783|1628.49|1
P|TST Inconnu|2264|15|gal_us|1081.97|18.68|1100.61|1101|2740.83|1
P|TST DC-3|62.65|60|gal_imp|11.37|19.95|31.28|32|93.56|0
P|TST Hélico H125|2960.652865323762|15|gal_us|1270.37|45.07|1315.44|1316|3639.82|0
P||2059|88|gal_imp|819.32|91.2|910.52|911|2723.1|1
N|TST C172/SP|924|30|L|243.33|14.44|257.78|258|null|0
N|TST DC-3|799|60|gal_us|173.91|23.96|197.87|198|null|0
N|TST Inconnu|2056.5967301115784|60|kg|2678.7|203.5|2882.2|2883|null|1
N||472.8|45|gal_us|225.94|55.99|281.93|282|null|1
N|TST Inconnu|3.3499999999999996|30|gal_us|1.61|37.35|38.93|39|null|1
N||786.115249865302|30|kg|1023.9|101.8|1125.7|1126|null|1
N|TST Twin O'tter|2327.298183973532|0|L|4210.14|0.0|4210.14|4211|null|1
N||1923.1577080437125|45|gal_us|919.06|55.99|975.05|976|null|1
N|TST DC-3|2509.4|15|gal_us|546.25|5.98|552.23|553|null|0
N|TST Hélico H125|59.15|45|kg|76.9|409.5|486.4|487|null|0
N|TST Inconnu|6.55|45|kg|8.5|152.6|161.2|162|null|1
N|TST A320|1038|15|L|6474.12|655.25|7129.38|7130|null|0
N||40.75|235|kg|53.1|797.0|850.1|851|null|1
N|TST A320|51.65|451|kg|257.7|15760.9|16018.6|16019|null|0
N||2669.6|45|gal_imp|1062.33|46.62|1108.95|1109|null|1
N|TST A320|1122|45|kg|5598.4|1572.6|7171.0|7171|null|0
N|TST C172/SP|1076|60|gal_us|74.85|7.67|82.52|83|null|0
N|TST Inconnu|1663.5626362069854|15|kg|2166.8|50.9|2217.7|2218|null|1
N|TST C172/SP|31.150000000000002|15|gal_imp|1.8|1.59|3.39|4|null|0
N||1231.28032376522|0|gal_imp|489.95|0.0|489.95|490|null|1
N|TST Hélico H125|1912.0400331560177|418|gal_imp|683.14|1045.9|1729.04|1730|null|0
N||1832.214361415746|15|kg|2386.5|50.9|2437.3|2438|null|1
N|TST A320|2497.3|60|L|15576.0|2621.0|18197.0|18197|null|0
N|TST C172/SP|60.65|60|gal_us|4.22|7.67|11.85|12|null|0
N||617.4|15|kg|804.2|50.9|855.0|855|null|1
N|TST A320|136.4|30|gal_us|224.74|346.2|570.94|571|null|0
N|TST Twin O'tter|10.05|15|gal_us|4.81|18.68|23.48|24|null|1
N|TST Inconnu|25|45|gal_us|11.96|55.99|67.95|68|null|1
N|TST Twin O'tter|2477.726793120294|60|kg|3227.2|203.5|3430.7|3431|null|1
N|TST DC-3|1292|60|kg|766.5|65.3|831.8|832|null|0
N|TST Hélico H125|2117|60|gal_imp|756.36|150.13|906.49|907|null|0
N|TST Hélico H125|41.449999999999996|30|gal_imp|14.82|75.06|89.88|90|null|0
N|TST DC-3|73.55|0|gal_imp|13.32|0.0|13.32|14|null|0
N|TST A320|1756.6771766597326|60|kg|8765.3|2096.8|10862.1|10863|null|0
N|TST Twin O'tter|313.4|0|gal_imp|124.71|0.0|124.71|125|null|1
N|TST Inconnu|63.55|15|kg|82.8|50.9|133.6|134|null|1
N|TST Twin O'tter|2144.7|60|kg|2793.5|203.5|2997.0|2997|null|1
N|TST A320|22.05|15|L|137.5|655.25|792.75|793|null|0
N|TST Twin O'tter|2476|0|L|4479.17|0.0|4479.17|4480|null|1
N|TST Twin O'tter|1191.10615206683|445|gal_imp|473.97|461.11|935.08|936|null|1
N|TST Twin O'tter|1970.4|15|gal_us|941.63|18.68|960.3|961|null|1
N|TST Twin O'tter|1958.8|38|gal_us|936.09|47.29|983.38|984|null|1
N||1870.5588077574287|60|kg|2436.4|203.5|2639.9|2640|null|1
N|TST DC-3|1476.3|0|kg|875.9|0.0|875.9|876|null|0
N|TST DC-3|1709|60|gal_us|372.01|23.96|395.96|396|null|0
N|TST Inconnu|2094|0|kg|2727.4|0.0|2727.4|2728|null|1
N|TST DC-3|16.75|15|L|13.75|22.64|36.53|37|null|0
N|TST C172/SP|659.6959820541642|60|L|173.75|29.03|202.64|203|null|0
N|TST C172/SP|1265.6|60|gal_us|88.06|7.67|95.69|96|null|0
N||2769.0406876082943|30|kg|3606.7|101.8|3708.4|3709|null|1
N|TST Inconnu|6|30|gal_imp|2.38|31.1|33.48|34|null|1
N|TST DC-3|1939.9428471953945|30|kg|1151.0|32.6|1183.6|1184|null|0
N|TST Twin O'tter|79.3|264|kg|103.3|895.4|998.7|999|null|1
N|TST A320|193.7808682897572|101|L|1208.62|4412.0|5620.62|5621|null|0
N|TST A320|1482.6|45|kg|7397.7|1572.6|8970.3|8971|null|0
N|TST C172/SP|1975.2764799222227|45|gal_imp|114.41|4.77|119.18|120|null|0
N|TST A320|48.75|0|kg|243.2|0.0|243.2|244|null|0
N|TST Twin O'tter|1764|45|gal_imp|701.95|46.62|748.57|749|null|1
N|TST Hélico H125|2629.2|60|kg|3416.4|546.0|3962.4|3963|null|0
N|TST A320|317.71496281987345|45|gal_imp|435.9|432.4|868.3|869|null|0
N|TST Inconnu|1823.6|0|gal_us|871.47|0.0|871.47|872|null|1
N||2256.701284434887|15|gal_us|1078.48|18.68|1097.12|1098|null|1
N|TST Inconnu|2385|15|L|4314.58|70.69|4385.14|4386|null|1
N|TST Inconnu|1700|349|gal_us|812.4|434.31|1246.71|1247|null|1
N||59.1|15|L|106.94|70.69|177.64|178|null|1
N|TST DC-3|2155|416|kg|1278.6|452.5|1731.1|1732|null|0
N|TST C172/SP|13.950000000000001|59|gal_us|0.95|7.52|8.48|9|null|0
N|TST C172/SP|707.5|30|gal_imp|40.97|3.18|44.18|45|null|0
N|TST Twin O'tter|2910.23375350503|45|kg|3790.6|152.6|3943.2|3944|null|1
N|TST Hélico H125|56.55|60|kg|73.5|546.0|619.5|620|null|0
N|TST Inconnu|931.6|15|kg|1213.4|50.9|1264.3|1265|null|1
N|TST A320|787|30|gal_imp|1079.75|288.27|1368.02|1369|null|0
N|TST Hélico H125|16.45|15|gal_imp|5.88|37.53|43.42|44|null|0
N|TST Twin O'tter|152.12114686530765|30|kg|198.1|101.8|299.9|300|null|1
N|TST DC-3|1859.0868493285004|15|gal_us|404.7|5.98|410.68|411|null|0
N|TST DC-3|52.05|45|kg|30.9|49.0|79.8|80|null|0
N|TST DC-3|55.949999999999996|0|gal_imp|10.14|0.0|10.14|11|null|0
N|TST C172/SP|1517.1|60|kg|287.6|20.9|308.5|309|null|0
N|TST Twin O'tter|1722|30|gal_imp|685.23|31.1|716.34|717|null|1
N|TST A320|38.25|60|kg|190.9|2096.8|2287.6|2288|null|0
N|TST Twin O'tter|1528|0|L|2764.17|0.0|2764.17|2765|null|1
N|TST Hélico H125|1367.2521087902924|45|L|2220.75|511.88|2732.62|2733|null|0
N|TST Inconnu|763|366|kg|993.8|1241.3|2235.2|2236|null|1
N||1310|45|kg|1706.3|152.6|1858.9|1859|null|1
N|TST Inconnu|8.65|15|gal_us|4.15|18.68|22.78|23|null|1
N|TST C172/SP|181.4|507|gal_us|12.62|64.65|77.27|78|null|0
N|TST Hélico H125|605.4|15|kg|786.7|136.5|923.2|924|null|0
N|TST Twin O'tter|1505.6556767455634|60|L|2723.75|282.64|3006.39|3007|null|1
N|TST C172/SP|2362.9|60|gal_us|164.37|7.67|172.04|173|null|0
N|TST Hélico H125|87.55|572|gal_imp|31.29|1431.23|1462.52|1463|null|0
N|TST Twin O'tter|843|321|gal_us|402.86|399.45|802.31|803|null|1
N||2618.9113106843843|0|kg|3411.1|0.0|3411.1|3412|null|1
N|TST Hélico H125|752.7|30|kg|978.1|273.0|1251.1|1252|null|0
N|TST A320|19.650000000000002|0|kg|98.0|0.0|98.0|98|null|0
N||47.849999999999994|45|gal_us|22.86|55.99|78.85|79|null|1
N|TST Twin O'tter|2048.475100691416|15|kg|2668.1|50.9|2719.0|2719|null|1
N|TST DC-3|69.95|15|L|57.64|22.64|80.28|81|null|0
N||1620.2|251|L|2930.97|1182.36|4113.33|4114|null|1
N|TST Twin O'tter|362.9|0|kg|472.7|0.0|472.7|473|null|1
N|TST Inconnu|550.7139969005993|536|kg|717.3|1817.9|2535.2|2536|null|1
N|TST Twin O'tter|78.25|60|gal_imp|31.13|62.17|93.3|94|null|1
N|TST C172/SP|867.0|60|kg|164.4|20.9|185.2|186|null|0
N|TST Twin O'tter|69.64999999999999|60|L|125.97|282.64|408.61|409|null|1
N|TST Inconnu|15.75|341|gal_us|7.52|424.36|431.88|432|null|1
N|TST Hélico H125|1091|30|gal_us|468.11|90.15|558.26|559|null|0
N|TST Inconnu|2163|15|gal_imp|860.72|15.55|876.27|877|null|1
N||1088.5|30|gal_imp|433.16|31.1|464.23|465|null|1
N|TST A320|149|0|L|929.38|0.0|929.38|930|null|0
N|TST DC-3|2224.2|30|kg|1319.6|32.6|1352.3|1353|null|0
N|TST Inconnu|2286.2|30|kg|2977.8|101.8|3079.5|3080|null|1
N|TST DC-3|2193|184|gal_imp|397.5|61.16|458.67|459|null|0
N|TST Twin O'tter|24.95|15|gal_imp|9.93|15.55|25.48|26|null|1
N||12.450000000000001|0|L|22.5|0.0|22.5|23|null|1
N|TST Inconnu|597.1|30|gal_us|285.34|37.35|322.69|323|null|1
N|TST C172/SP|843|0|kg|159.8|0.0|159.8|160|null|0
N|TST DC-3|63.186863553900004|45|kg|37.5|49.0|86.4|87|null|0
N||1885.999371796176|38|gal_imp|750.49|39.38|789.87|790|null|1
N|TST Inconnu|2335.117964822199|15|gal_imp|929.22|15.55|944.77|945|null|1
N|TST Hélico H125|984|30|gal_imp|351.57|75.06|426.63|427|null|0
N||28.150000000000002|30|gal_imp|11.21|31.1|42.28|43|null|1
N|TST Inconnu|2443.8|0|gal_us|1167.86|0.0|1167.86|1168|null|1
N|TST DC-3|2305|60|gal_us|501.78|23.96|525.7|526|null|0
N||1418|15|kg|1846.9|50.9|1897.8|1898|null|1
N|TST Inconnu|131.58383609489405|45|kg|171.4|152.6|324.0|324|null|1
N|TST Inconnu|1043.6|299|kg|1359.3|1014.1|2373.4|2374|null|1
N|TST DC-3|1083|60|gal_imp|196.29|19.95|216.24|217|null|0
N|TST C172/SP|1266|0|gal_imp|73.32|0.0|73.32|74|null|0
N|TST A320|1316.6445687731996|30|L|8212.12|1310.5|9522.62|9523|null|0
N|TST A320|53.4|60|kg|266.4|2096.8|2363.2|2364|null|0
N|TST DC-3|10.25|15|kg|6.1|16.3|22.4|23|null|0
N|TST Hélico H125|634.0932772442911|15|gal_us|272.06|45.07|317.14|318|null|0
N|TST DC-3|83.35|30|gal_imp|15.12|9.96|25.08|26|null|0
N|TST Inconnu|65.05|45|kg|84.7|152.6|237.4|238|null|1
N|TST DC-3|11.25|0|gal_us|2.46|0.0|2.46|3|null|0
N|TST DC-3|76.14999999999999|45|gal_us|16.58|17.98|34.53|35|null|0
N|TST C172/SP|753.3|60|L|198.33|29.03|227.36|228|null|0
N|TST Hélico H125|62.949999999999996|213|L|102.25|2422.88|2525.12|2526|null|0
N|TST C172/SP|70|0|L|18.47|0.0|18.47|19|null|0
N||74.55|60|gal_imp|29.67|62.17|91.84|92|null|1
N|TST Hélico H125|202.14036274500774|45|gal_imp|72.23|112.6|184.83|185|null|0
N|TST Hélico H125|896|30|gal_imp|320.14|75.06|395.2|396|null|0
N|TST Inconnu|604|45|kg|786.7|152.6|939.3|940|null|1
N|TST A320|884|60|gal_us|1456.55|692.39|2148.94|2149|null|0
N|TST A320|65.95|15|gal_imp|90.49|144.13|234.62|235|null|0
N|TST C172/SP|1094|30|gal_us|76.1|3.82|79.91|80|null|0
N|TST C172/SP|901|45|L|237.22|21.67|259.03|260|null|0
N|TST Hélico H125|2286.4|60|gal_us|981.04|180.3|1161.33|1162|null|0
N|TST Hélico H125|1487.4|487|gal_us|638.21|1463.41|2101.62|2102|null|0
N|TST Twin O'tter|2141|111|gal_us|1023.19|138.14|1161.29|1162|null|1
N|TST Twin O'tter|2633|45|L|4763.19|211.94|4975.14|4976|null|1
""";

    static double D(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

    static void PariteSitePythonTests()
    {
        Console.WriteLine("== 24. Fuel : réponse réelle du site (PHP) -> onglet = fuel-planner Python ==");
        var avecPrix = FuelStats.Parse(PhpPayload);
        var sansPrix = FuelStats.Parse(PhpPayloadSansPrix);
        Check(avecPrix.FleetTypes.Count == 5, "5 types d'avion lus dans la sortie PHP");
        Check(avecPrix.FindByLabel("TST C172/SP") != null, "libellé avec '/' (échappé \\/ par json_encode) retrouvé");
        Check(avecPrix.FindByLabel("TST Hélico H125")?.Category == "Helico" && avecPrix.FindByLabel("TST Hélico H125").DefaultDensity == FuelUnits.JetA1DensityKgPerL, "libellé accentué retrouvé, Helico = Jet A1");
        Check(avecPrix.FindByLabel("TST Twin O'tter")?.Category == "" && avecPrix.FindByLabel("TST Twin O'tter").DefaultDensity == FuelUnits.AvgasDensityKgPerL, "type NULL en base : catégorie vide, Avgas");
        Check(avecPrix.FindByLabel("TST Hélico H125").ConsoKgPerH == 546, "conso horaire entière (546, sans décimale dans le JSON) lue");
        Check(avecPrix.PrixKg == 0.9137 && sansPrix.PrixKg == null, "prix_kg lu ; prix null (variable absente) : pas de prix");

        int n = 0;
        var ecarts = new List<string>();
        foreach (var line in PythonCases.Split('\n'))
        {
            var f = line.Trim('\r').Split('|');
            if (f.Length != 11) continue;
            n++;
            var stats = f[0] == "P" ? avecPrix : sansPrix;
            var st = new FuelPlannerState();
            st.SetAircraft(f[1], stats);
            st.SetManualDistance(D(f[2]));
            st.ReserveMin = D(f[3]);
            st.SetUnit(f[4]);
            var r = st.Compute(stats);
            double? cout = f[9] == "null" ? null : D(f[9]);
            bool ok = r.Ok && r.Trip == D(f[5]) && r.Reserve == D(f[6]) && r.Total == D(f[7])
                      && r.TotalCeil == int.Parse(f[8], CultureInfo.InvariantCulture) && r.Cost == cout
                      && r.Choice.GlobalFallback == (f[10] == "1");
            if (!ok)
                ecarts.Add(line.Trim('\r') + " -> C# " + (r.Ok ? r.Trip + "|" + r.Reserve + "|" + r.Total + "|" + r.TotalCeil + "|" + r.Cost + "|" + (r.Choice.GlobalFallback ? 1 : 0) : r.Message));
        }
        // Chiffre principal de l'onglet (« Total to load ») sur un total qui tombe sur ,x5 : Python arrondit
        // la valeur binaire exacte (26,050000000000001 -> 26,1), Math.Round(x, 1) de .NET non (-> 26,0).
        foreach (var (label, dist, res, want, wantCost) in new[] { ("TST Inconnu", 20.0, 0.0, 27, 23.85), ("TST C172/SP", 2000.0, 60.0, 401, 365.57) })
        {
            var st = new FuelPlannerState();
            st.SetAircraft(label, avecPrix);
            st.SetManualDistance(dist);
            st.ReserveMin = res;
            var r = st.Compute(avecPrix);
            Check(r.Ok && r.TotalCeil == want && r.TotalCeil >= r.Kg.TotalKgCeil && r.Cost == wantCost,
                  "« Total to load » " + label + " " + dist + " NM " + res + " min = " + want + " kg et coût " + wantCost + " comme le Python, jamais sous le besoin réel"
                  + " (obtenu " + r.TotalCeil + " kg, besoin " + r.Kg?.TotalKgCeil + ", coût " + r.Cost + ")");
        }
        Check(n == 300, "300 cas de référence Python lus (" + n + ")");
        Check(ecarts.Count == 0, "300 cas (avion, distance, réserve, unité, avec et sans prix) : mêmes chiffres que le Python"
              + (ecarts.Count > 0 ? " — " + ecarts.Count + " écarts, ex. : " + string.Join(" ; ", ecarts.GetRange(0, Math.Min(3, ecarts.Count))) : ""));
    }

    // ---------------------------------------------------------------- cycle de vie réel dans SimAddon
    static void RunInSta(Action body)
    {
        Exception error = null;
        bool crossThreadBefore = Control.CheckForIllegalCrossThreadCalls;
        var th = new Thread(() =>
        {
            try
            {
                DiagFenetres.SurveillerFil();
                WindowsFormsSynchronizationContext.AutoInstall = true;
                body();
            }
            catch (Exception ex) { error = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Control.CheckForIllegalCrossThreadCalls = crossThreadBefore;
        Check(error == null, "cycle de vie de l'onglet sans exception" + (error != null ? " : " + error : ""));
    }

    static void Pump(int ms = 200)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }
    }

    static SimEventArg Ev(SimEventArg.EventType t, string v) => new SimEventArg { reason = t, value = v };

    /// <summary>Lance une action sur un autre thread (comme un événement venu d'un timer), renvoie son exception.</summary>
    static Exception OnOtherThread(Action a)
    {
        Exception err = null;
        var t = new Thread(() => { try { a(); } catch (Exception ex) { err = ex; } });
        t.Start();
        t.Join();
        return err;
    }

    static void CycleDeVieOngletTests()
    {
        Console.WriteLine("== 25. Fuel : cycle de vie réel dans SimAddon (le site n'est appelé qu'à l'ouverture de l'onglet) ==");
        // comme sous débogueur : un accès à un contrôle depuis un autre thread lève une exception
        Control.CheckForIllegalCrossThreadCalls = true;

        string dir = Path.Combine(Path.GetTempPath(), "simaddon-fuel-testeur-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        int calls = 0;
        DateTime now = new DateTime(2026, 12, 2, 18, 0, 0, DateTimeKind.Utc);
        Func<string, CancellationToken, Task<string>> site = (url, ct) => { Interlocked.Increment(ref calls); return Task.FromResult(PhpPayload); };
        // copie locale de la veille (30 h) : périmée, comme chez un pilote qui revient le lendemain
        File.WriteAllText(Path.Combine(dir, FuelStatsCache.FileName),
            "{\"source_url\":\"https://skywings.ovh/api/api_fuel_stats.php\",\"downloaded_at_utc\":\"" + now.AddHours(-30).ToString("o") + "\",\"payload\":" + PhpPayload + "}");

        Form form = null;
        try
        {
            // ordre de Form1 : registerPage() et ajout au TabControl, fenêtre montrée, puis init() après le chargement du site
            form = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new System.Drawing.Point(-3000, -3000), Size = new System.Drawing.Size(600, 500) };
            var tabs = new TabControl { Dock = DockStyle.Fill };
            form.Controls.Add(tabs);
            var recorder = new TabPage { Text = "Recorder" };
            tabs.TabPages.Add(recorder);
            var ctrl = new FuelPlannerCtrl();
            ctrl.SetCacheForTests(new FuelStatsCache(dir, "https://skywings.ovh/", site, () => now));
            TabPage fuelPage = ctrl.registerPage();
            tabs.TabPages.Add(fuelPage);
            form.Show();
            Pump();
            Check(calls == 0, "démarrage de SimAddon (onglet Recorder affiché) : aucune requête");

            var data = (SimDataManager.simData)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SimDataManager.simData));
            ctrl.init(ref data);
            Pump();
            Check(calls == 0, "init() du plugin : aucune requête");

            ctrl.ManageSimEvent(null, Ev(SimEventArg.EventType.SETAIRCRAFT, "TST Inconnu"));
            for (int i = 0; i < 3; i++) { ctrl.updateSituation(new situation()); Pump(50); }
            Check(calls == 0, "onglet jamais ouvert : choix de l'avion (même inconnu) et positions n'appellent pas le site");

            tabs.SelectedTab = fuelPage;
            Pump();
            Check(calls == 1, "clic sur l'onglet Fuel avec une copie de 30 h : une requête (" + calls + ")");
            var cb = (ComboBox)typeof(FuelPlannerCtrl).GetField("cbAircraft", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(ctrl);
            Check(cb.Items.Count == 5, "liste des avions remplie après l'ouverture (" + cb.Items.Count + ")");

            for (int i = 0; i < 3; i++)
            {
                tabs.SelectedTab = recorder; Pump(50);
                tabs.SelectedTab = fuelPage; Pump(50);
            }
            form.WindowState = FormWindowState.Minimized; Pump(50);
            form.WindowState = FormWindowState.Normal; Pump(50);
            Check(calls == 1, "va-et-vient entre onglets, réduire / restaurer : toujours une seule requête (" + calls + ")");

            // le pilote choisit dans Recorder un avion d'un type absent de la copie, onglet Fuel caché
            tabs.SelectedTab = recorder; Pump(50);
            now = now.AddMinutes(5);
            ctrl.ManageSimEvent(null, Ev(SimEventArg.EventType.SETAIRCRAFT, "TST Nouveau type"));
            Pump();
            Check(calls == 1, "avion de type inconnu choisi, onglet Fuel caché : aucune requête (" + calls + ")");
            tabs.SelectedTab = fuelPage;
            Pump();
            Check(calls == 2, "ouverture de l'onglet avec ce type inconnu : un rafraîchissement (" + calls + ")");
            tabs.SelectedTab = recorder; Pump(50);
            tabs.SelectedTab = fuelPage; Pump(50);
            Check(calls == 2, "réouverture avec le même type inconnu : aucune nouvelle requête (" + calls + ")");

            // le lendemain, SimAddon resté ouvert sur un autre onglet
            tabs.SelectedTab = recorder; Pump(50);
            now = now.AddHours(25);
            for (int i = 0; i < 3; i++) { ctrl.updateSituation(new situation()); Pump(50); }
            ctrl.ManageSimEvent(null, Ev(SimEventArg.EventType.SETAIRCRAFT, "TST A320"));
            Pump();
            Check(calls == 2, "copie périmée, onglet Fuel non affiché : ni positions ni avion connu n'appellent le site (" + calls + ")");
            tabs.SelectedTab = fuelPage;
            Pump();
            Check(calls == 3, "retour sur l'onglet Fuel 25 h après : une nouvelle requête (" + calls + ")");

            // les événements des autres plugins peuvent arriver d'un autre thread : pas d'accès illégal aux contrôles
            var err = OnOtherThread(() =>
            {
                ctrl.ManageSimEvent(null, Ev(SimEventArg.EventType.SETDEPARTURE, "LFPG"));
                ctrl.ManageSimEvent(null, Ev(SimEventArg.EventType.SETAIRCRAFT, "TST DC-3"));
            });
            Pump();
            Check(err == null, "événements reçus d'un autre thread, onglet affiché : pas d'accès illégal" + (err != null ? " (" + err.GetType().Name + ")" : ""));
            Check(ctrl.State.Departure == "LFPG" && ctrl.State.Aircraft == "TST DC-3", "événements d'un autre thread appliqués sur le thread de la fenêtre (" + ctrl.State.Departure + " / " + ctrl.State.Aircraft + ")");
            err = OnOtherThread(() => ctrl.updateSituation(new situation()));
            Pump();
            Check(err == null, "updateSituation depuis un autre thread : pas d'accès illégal");

            // onglet masqué par le pilote (plugins.json, Visible=false) : jamais ajouté au TabControl
            var hidden = new FuelPlannerCtrl();
            hidden.registerPage();
            hidden.init(ref data);
            err = OnOtherThread(() =>
            {
                hidden.ManageSimEvent(null, Ev(SimEventArg.EventType.SETAIRCRAFT, "TST A320"));
                hidden.ManageSimEvent(null, Ev(SimEventArg.EventType.SETDESTINATION, "LFML"));
                hidden.updateSituation(new situation());
            });
            Pump();
            Check(err == null && hidden.CurrentCache == null, "onglet Fuel masqué : événements sans exception, aucun accès au site ni au fichier local");
            hidden.Dispose();
            Check(calls == 3, "bilan : 3 requêtes en 25 h d'utilisation (" + calls + ")");
        }
        finally
        {
            try { form?.Close(); form?.Dispose(); } catch { }
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
