namespace IWEngine.CallOfDuty;

public enum ExpansionRules { [Title( "On Its Maps" )] Auto, Always, Never }

/// <summary>The rules of the expansion United Offensive: other weapons to start with, ranks, sprinting and more kinds of grenades.</summary>
static class Expansion
{
	[Title( "United Offensive" ), Group( "Call of Duty" ), Order( -4 )]
	[ConVar( "cod.united_offensive", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Play by the rules of the expansion: its weapons to start with, battle ranks, sprinting, smoke grenades and satchel charges. Usually only on its own maps." )]
	public static ExpansionRules Rules { get; set; }

	/// <summary>Whether they count right now, on the map that everyone is on.</summary>
	internal static bool IsOn { get; private set; }

	/// <summary>Whether they would count on a map.</summary>
	public static bool CountsOn( MapKind map ) => Sandbox.Mounting.Directory.Get( GameMount.Id ) is GameMount { IsMounted: true, HasExpansion: true } && Rules switch { ExpansionRules.Always => true, ExpansionRules.Never => false, _ => map is { IsNewer: true } };

	/// <summary>Look which map it is, once in a while.</summary>
	internal static void Update( Scene scene ) => IsOn = CountsOn( MapKind.Find( scene.GetAllComponents<MapFiller>().FirstOrDefault()?.Map ) );
}
