using System;

namespace Source1.Doi;

/// <summary>
/// Day of Infamy. A Source 1 game whose content lives in the <c>doi</c> folder: its own VPKs first, then the
/// <c>content</c> VPKs holding assets imported from CS:GO, DoD:S, L4D2 and Portal 2, then loose files, which is
/// the order of its gameinfo.txt search paths.
/// </summary>
public sealed partial class Mount : SourceGameMount
{
	protected override string ContentDirectory => "doi";
	public override string Ident => "doi";
	public override string Title => "Day of Infamy";
	public override long AppId => 447820;

	// Maps place spawns with ins_spawnpoint; a few also carry a plain info_player_start.
	internal override IEnumerable<string> PlayerStartClasses => ["info_player_start", "ins_spawnpoint"];

	// Its viewmodel hands and character models use a lit-model shader of the game's own. It takes the usual base, bump and phong parameters.
	// Parts a weapon wears that carry a piece on a bone of their own, which the weapon's skeleton lacks. The pieces never move, but
	// merged onto the weapon the engine places such a bone differently from one frame to the next under the viewmodel's squeeze, which
	// shifted the M1 carbines' rear sight off its front sight.
	private static readonly (string Part, string Bone)[] LoosePieces =
	[
		("/a_iron_m1a1_s.mdl", "ClosedSight"), ("/a_magazine_m1a1_15.mdl", "Magazine_def"),
		("/a_thompson_mag_20.mdl", "MAG_20"), ("/a_warhead_bazooka_1.mdl", "R_1"),
	];

	internal override bool SkinsToParent( string modelPath, string bone ) => LoosePieces.Any( x =>
		bone.Equals( x.Bone, StringComparison.OrdinalIgnoreCase ) && modelPath.Contains( x.Part, StringComparison.OrdinalIgnoreCase ) );

	internal override string ResolveShader( string shader ) => shader == "surfaceggx" ? "vertexlitgeneric" : shader;

	// A soldier's voice is a unit, such as "American01" or "Scottish". Its lines are the sound events "Voice_Response_<unit>.<Line>",
	// numbered for their variants, and the callouts of its radial menu, "Radial_<unit>.UnSupp_<Call>". DOI announces an enemy by the
	// compass direction it is in, which fills {1} (see VoiceSuffix).
	protected internal override string[] VoicePatterns( string prefix, VoiceLine line ) => line switch
	{
		VoiceLine.Alert or VoiceLine.AlertNpc => ["Radial_{0}.UnSupp_EnemySpotted_{1}"],
		VoiceLine.Pain => ["Voice_Response_{0}.Wounded"],
		VoiceLine.Death => ["Voice_Response_{0}.Death"],
		VoiceLine.Reload => ["Voice_Response_{0}.Reloading"],
		VoiceLine.Grenade => ["Voice_Response_{0}.GrenadeSpotted"],
		VoiceLine.Fear => ["Voice_Response_{0}.UnderSuppression"],
		VoiceLine.Idle or VoiceLine.Greet => ["Voice_Response_{0}.StatusReportImFine"],
		VoiceLine.Assault => ["Voice_Response_{0}.MeleeCharged"],
		VoiceLine.Kick => ["Voice_Response_{0}.Melee"],
		VoiceLine.Kill => ["Radial_{0}.UnSupp_EnemyDown"],
		VoiceLine.Follow => ["Radial_{0}.UnSupp_Go"],
		VoiceLine.Unfollow => ["Radial_{0}.UnSupp_HoldPosition"],
		_ => []
	};

	private protected override IEnumerable<ContentSource> FindContent( InitializeContext context )
	{
		var fs = context.GetFileSystem( AppId );
		if ( fs?.FileExists( $"{ContentDirectory}/gameinfo.txt" ) != true )
			return null;

		var sources = new List<ContentSource>();
		foreach ( var folder in new[] { ContentDirectory, $"{ContentDirectory}/content" } )
		{
			if ( !fs.DirectoryExists( folder ) ) continue;
			foreach ( var name in fs.FindFile( folder, "*_dir.vpk" ).Order( StringComparer.OrdinalIgnoreCase ) )
				sources.Add( new( fs, $"{folder}/{name}", true ) );
		}
		sources.Add( new( fs, ContentDirectory, false ) );
		return sources;
	}
}
