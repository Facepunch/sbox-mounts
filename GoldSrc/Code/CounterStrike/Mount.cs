namespace GoldSrc;

public class CounterStrikeMount : GameMount
{
	internal override GoldSrcSurfaceProfile SurfaceProfile => GoldSrcSurfaceProfile.CounterStrike;
	internal override bool IsPlayerStart( string name ) => name == "info_vip_start";
	internal override bool UseModelHull( string path ) =>
		Path.GetFileName( path ).ToLowerInvariant() is "pshell.mdl" or "rshell.mdl" or "rshell_big.mdl";

	internal override bool TrySpawnPointEntity( Maps.MapBuilder map, Bsp.BspFile bsp, Bsp.Entity entity ) =>
		entity.ClassName == "hostage_entity" ? TrySpawnNpc( map, bsp, entity ) : base.TrySpawnPointEntity( map, bsp, entity );

	internal override void MountGameEntities( MountContext context, GameplayModels models ) =>
		CounterStrike.SniperScope.Mount( this, context );

	public override string Ident => "cstrike";
	public override string Title => "Counter-Strike";
	public override long AppId => 10;
	public override IReadOnlyList<string> GameDirs { get; } = ["cstrike_hd", "cstrike"];
}

public class ConditionZeroMount : CounterStrikeMount
{
	internal override string BaseGame => "cstrike";
	public override string Ident => "czero";
	public override string Title => "Counter-Strike: Condition Zero";
	public override long AppId => 80;
	public override IReadOnlyList<string> GameDirs { get; } = ["czero_hd", "czero", "cstrike"];
}
