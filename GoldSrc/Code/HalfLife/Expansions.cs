using GoldSrc.Bsp;
using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc;

public abstract class HalfLifeExpansionMount : GameMount
{
	internal override string PushableSlideSample => HalfLifeMount.PushboxSample;
	internal override IReadOnlyList<string> CdTracks => HalfLifeMount.Soundtrack;
	internal override IReadOnlyList<string> SpeakerPresets => HalfLifeMount.ChapterAnnouncements;

	internal override bool TrySpawnPointEntity( MapBuilder map, BspFile bsp, Entity entity )
	{
		var model = entity.ClassName switch
		{
			"monster_barney" => "models/barney.mdl",
			"monster_scientist" or "monster_sitting_scientist" => "models/scientist.mdl",
			"monster_gman" => "models/gman.mdl",
			_ => null
		};
		if ( model is null ) return false;

		var go = MapBuilder.CreatePoint( entity );
		var body = entity.GetInt( "body" );
		var skin = entity.GetInt( "skin" );
		if ( entity.ClassName is "monster_scientist" or "monster_sitting_scientist" )
		{
			body = ScientistBase.ResolveBody( body, go );
			if ( body == 2 ) skin = 1;
		}
		var actor = map.SpawnMonster( go, entity, model, body, skin );
		if ( entity.ClassName == "monster_sitting_scientist" ) actor.IdleSequence = SittingScientist.RandomPose();
		return true;
	}
}

public class OpposingForceMount : HalfLifeExpansionMount
{
	internal override bool IsPlayerStart( string name ) => name == "info_ctfspawn";
	public override string Ident => "opfor";
	public override string Title => "Half-Life: Opposing Force";
	public override long AppId => 50;
	public override IReadOnlyList<string> GameDirs => ["gearbox_hd", "gearbox"];
}

public class BlueShiftMount : HalfLifeExpansionMount
{
	public override string Ident => "bshift";
	public override string Title => "Half-Life: Blue Shift";
	public override long AppId => 130;
	public override IReadOnlyList<string> GameDirs => ["bshift_hd", "bshift"];
}
