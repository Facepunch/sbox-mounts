namespace GoldSrc;

public class DayOfDefeatMount : GameMount
{
	internal override GoldSrcSurfaceProfile SurfaceProfile => GoldSrcSurfaceProfile.DayOfDefeat;
	internal override bool IsPlayerStart( string name ) => name is "info_player_allies" or "info_player_axis" or "info_initial_player_allies" or "info_initial_player_axis";
	internal override Maps.MapEntity CreateVolumeEntity( Bsp.Entity entity, BBox bounds, Bsp.BspFile bsp )
	{
		if ( entity.ClassName != "dod_trigger_sandbag" ) return null;
		var area = Maps.MapBuilder.CreatePoint( entity );
		area.IsStatic = true;
		area.WorldRotation = Rotation.Identity;
		var nest = area.AddComponent<DayOfDefeat.MachineGunNest>();
		nest.Bounds = bounds;
		nest.FacingYaw = entity.Angles.yaw;
		nest.FacingRange = System.Math.Clamp( entity.GetInt( "sandbag_range", 5 ), 0, 180 );
		return nest;
	}

	public override string Ident => "dod";
	public override string Title => "Day of Defeat";
	public override long AppId => 30;
	public override IReadOnlyList<string> GameDirs { get; } = ["dod_hd", "dod"];
}
