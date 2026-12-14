namespace SourceEngine2.ApertureDeskJob;

sealed class GameMount : Base.GameMount
{
	public override string Ident => "deskjob";
	public override string Title => "Aperture Desk Job";
	public override long? SteamAppId => 1902490;
	protected override string ContentPath => "game/steampal/pak01_dir.vpk";

	internal override string ResolveShader( string shader ) => shader == "steampal_2way_blend_mask.vfx"
		? "shaders/deskjob/blend_mask.shader" : base.ResolveShader( shader );

	internal override string[] SurfaceSoundBanks =>
		["soundevents_physics_surfaces",
		 "soundevents_physics_breakables",
		 "soundevents_physics_breakables_game",
		 "soundevents_physics_bullet_impacts_game",
		 "soundevents_physics_bullet_impacts_generic",
		 "soundevents_physics_props_game",
		 "soundevents_physics_props_generic"];
}
