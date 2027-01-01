using System;

namespace Source1.Doi;

/// <summary>Options for what Day of Infamy's soldiers say. Only the server or its admins may change them, and they apply to everyone.</summary>
public static class Options
{
	[ConVar( "doi_npc_voices", ConVarFlags.Server | ConVarFlags.Replicated | ConVarFlags.Saved, Help = "Day of Infamy soldiers speak. Turn this off for silent soldiers." )]
	public static bool NpcVoices { get; set; } = true;

	[ConVar( "doi_npc_callouts", ConVarFlags.Server | ConVarFlags.Replicated | ConVarFlags.Saved, Help = "Day of Infamy soldiers call out what they do and see: the enemy and its compass direction, kills, and orders to follow or hold. Their other lines are not affected." )]
	public static bool NpcCallouts { get; set; } = true;
}

public sealed partial class Mount
{
	/// <summary>The lines that are calls to others, rather than reactions to what happens to the soldier.</summary>
	static bool IsCallout( VoiceLine line ) => line is VoiceLine.Alert or VoiceLine.AlertNpc or VoiceLine.Kill or VoiceLine.Follow or VoiceLine.Unfollow;

	protected internal override bool AllowsVoice( VoiceLine line ) => Options.NpcVoices && (Options.NpcCallouts || !IsCallout( line ));

	static readonly string[] Compass = ["North", "NorthEast", "East", "SouthEast", "South", "SouthWest", "West", "NorthWest"];

	/// <summary>
	/// DOI soldiers name the direction of the enemy they spot by the compass. A map's north is the way its overview points, which a
	/// map file does not say, so north is taken as +Y, as Source's own overviews do, and east as +X.
	/// </summary>
	protected internal override string VoiceSuffix( Sandbox.Npcs.BaseNpc npc, VoiceLine line, GameObject lookAt )
	{
		if ( line is not (VoiceLine.Alert or VoiceLine.AlertNpc) || !lookAt.IsValid() ) return null;
		var offset = lookAt.WorldPosition - npc.WorldPosition;
		if ( offset.WithZ( 0 ).LengthSquared < 1 ) return null;
		var bearing = MathF.Atan2( offset.x, offset.y ) * 180 / MathF.PI;
		return Compass[(int)MathF.Round( (bearing + 360) % 360 / 45 ) % 8];
	}
}
