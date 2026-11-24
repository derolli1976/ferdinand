namespace Ferdinand.App.ViewModels;

/// <summary>Eintrag einer Auswahlliste: Wert und angezeigter Text.</summary>
public sealed record Option<T>(T Value, string Label);
