// Modified from Jasper0122/CLI-Anything-Arcgis-Pro (Apache-2.0). See CHANGES.md.
using System;
using System.Linq;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Framework.Contracts;
using ArcGIS.Desktop.Framework.Dialogs;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Layouts;
using ArcGIS.Desktop.Mapping;

namespace ProSimpleMapExport
{
    /// <summary>
    /// Ribbon button: export the active layout (or the project's first layout) to a 300dpi PDF.
    ///
    /// This runs IN-PROCESS inside ArcGIS Pro, so it operates on the live, open project —
    /// exactly the "watch it happen in the app" experience an external ArcPy process cannot give.
    /// All ArcGIS objects must be touched on the MCT (main CIM thread) via QueuedTask.Run.
    /// </summary>
    internal class ExportLayoutButton : Button
    {
        protected override async void OnClick()
        {
            // 1) Pick an output path on the UI thread (SaveFileDialog is a WPF/UI-thread API).
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export layout to PDF",
                Filter = "PDF files (*.pdf)|*.pdf",
                FileName = "layout_export.pdf",
                OverwritePrompt = true
            };
            if (dlg.ShowDialog() != true)
                return; // user cancelled

            string outPath = dlg.FileName;

            try
            {
                // 2) Do all ArcGIS work on the MCT.
                string message = await QueuedTask.Run(() =>
                {
                    // Prefer the layout the user is currently looking at...
                    Layout layout = LayoutView.Active?.Layout;

                    // ...otherwise fall back to the first layout in the project.
                    if (layout == null)
                    {
                        LayoutProjectItem item =
                            Project.Current.GetItems<LayoutProjectItem>().FirstOrDefault();
                        layout = item?.GetLayout();
                    }

                    if (layout == null)
                        return "This project has no layout to export.";

                    var pdf = new PDFFormat
                    {
                        OutputFileName = outPath,
                        Resolution = 300,
                        DoCompressVectorGraphics = true,
                        ImageCompression = ImageCompression.Adaptive
                    };

                    if (!pdf.ValidateOutputFilePath())
                        return $"Output path is invalid or in use: {outPath}";

                    layout.Export(pdf);
                    return $"Exported layout {layout.Name} to\n{outPath}";
                });

                MessageBox.Show(message, "AI Bridge");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Export failed: {ex.Message}", "AI Bridge");
            }
        }
    }
}
