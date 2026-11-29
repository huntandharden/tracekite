namespace TraceKite.Desktop;

public sealed record DiagnosticRun(DateTimeOffset Time, Guid DeviceId, string Device, string Host, int Port, string Command, string Status, string Output)
{
    public string DisplayTime => Time.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss");

    public string ExportText() => $"{DisplayTime}  |  {Device} ({Host}, port {Port})  |  {Status}\n$ {Command}\n{Output}";
}
