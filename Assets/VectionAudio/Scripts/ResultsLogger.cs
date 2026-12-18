using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace VectionAudio
{
    /// <summary>
    /// Écrit les résultats dans des fichiers CSV locaux (séparateur « ; » et virgule décimale,
    /// pour qu'Excel en français les ouvre directement). Aucun accès réseau.
    /// Si le dossier prévu n'est pas accessible en écriture, le dossier suivant de la liste est utilisé.
    /// </summary>
    public sealed class ResultsLogger
    {
        static readonly UTF8Encoding Utf8WithBom = new UTF8Encoding(true);
        static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        static readonly char[] SpecialChars = { ';', '"', '\n', '\r' };

        public string Folder { get; private set; }
        public string LastError { get; private set; }
        public bool IsReady { get { return Folder != null; } }

        public ResultsLogger(params string[] candidates)
        {
            foreach (string c in candidates)
            {
                if (string.IsNullOrEmpty(c)) continue;
                try
                {
                    Directory.CreateDirectory(c);
                    string probe = Path.Combine(c, ".test_ecriture");
                    File.WriteAllText(probe, "ok");
                    File.Delete(probe);
                    Folder = c;
                    return;
                }
                catch (Exception e)
                {
                    LastError = c + " : " + e.Message;
                }
            }
        }

        /// <summary>Nombre avec virgule décimale (ex. 12,35).</summary>
        public static string Num(double v, int decimals)
        {
            if (double.IsNaN(v)) return "";
            return v.ToString("F" + decimals, CultureInfo.InvariantCulture).Replace('.', ',');
        }

        static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.IndexOfAny(SpecialChars) >= 0) return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        static string Join(IList<string> values)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0) sb.Append(';');
                sb.Append(Escape(values[i]));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Ajoute des lignes à un fichier CSV (l'en-tête est écrit si le fichier n'existe pas).
        /// Si le fichier est verrouillé (ouvert dans Excel, par exemple), les lignes vont dans
        /// un fichier de secours daté, pour ne rien perdre.
        /// </summary>
        public bool AppendRows(string fileName, string[] header, IList<string[]> rows)
        {
            if (Folder == null) return false;
            if (rows.Count == 0) return true;
            var sb = new StringBuilder();
            foreach (string[] r in rows) sb.Append(Join(r)).Append("\r\n");
            string path = Path.Combine(Folder, fileName);
            try
            {
                WriteWithHeader(path, header, sb.ToString());
                return true;
            }
            catch (Exception e)
            {
                LastError = e.Message;
                try
                {
                    string backup = Path.Combine(Folder, Path.GetFileNameWithoutExtension(fileName) + "_secours_"
                                    + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".csv");
                    WriteWithHeader(backup, header, sb.ToString());
                    LastError = "Fichier « " + fileName + " » verrouillé (ouvert dans Excel ?). Lignes écrites dans "
                                + Path.GetFileName(backup);
                }
                catch (Exception e2)
                {
                    LastError = e2.Message;
                }
                return false;
            }
        }

        static void WriteWithHeader(string path, string[] header, string content)
        {
            if (!File.Exists(path)) File.WriteAllText(path, Join(header) + "\r\n", Utf8WithBom);
            File.AppendAllText(path, content, Utf8NoBom);
        }
    }
}
