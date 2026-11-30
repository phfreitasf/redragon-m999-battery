// Diagnóstico: lista no console os aparelhos encontrados e a bateria de cada um.
// Compilar: csc /nologo /main:Listar /out:bin\Listar.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll src\MouseBattery.cs tools\Listar.cs
using System;
static class Listar {
    static void Main() {
        Console.WriteLine("Redragon M999: " + (Mouse.FindPath() == null ? "receptor não encontrado" : Mouse.ReadBattery() + "%"));
        var devs = Logi.FindAll();
        if (devs.Count == 0) Console.WriteLine("Logitech: nenhum aparelho pareado encontrado");
        foreach (var d in devs) { int v = Logi.ReadBattery(d); Console.WriteLine(d.Name + " (slot " + d.Slot + "): " + Theme.Word(v) + " (" + v + "%)"); }
    }
}
