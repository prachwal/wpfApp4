namespace WpfApp4.Terminal.Screen;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Nazwa jest wymagana przez kontrakt VT100.")]
public enum LineAttribute : byte { SingleWidth, DoubleWidth, DoubleHeightTop, DoubleHeightBottom }
