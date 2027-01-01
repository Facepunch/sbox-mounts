namespace SourceEngine2.Deadlock;

sealed partial class GameMount : Base.GameMount
{
	public override string Ident => "deadlock";
	public override string Title => "Deadlock";
	public override long? SteamAppId => 1422450;
	protected override string ContentPath => "game/citadel/pak01_dir.vpk";

	protected override bool CubemapFogFadesWithHeight => true;
	internal override bool ParticlesAreLit => true;
	internal override bool OverlaysUseSurfaceLightmap => true;

	internal override bool IncludeMap( string name ) => name != "start";

	protected override string ResolveMapEntity( string name ) => name switch
	{
		"info_team_spawn" => "info_player_start",
		"citadel_prop_dynamic" => "prop_dynamic",
		_ => name
	};
}
