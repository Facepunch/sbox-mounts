namespace Source1.Tf2;

public sealed class Mount : SourceGameMount
{
	protected override string ContentDirectory => "tf";
	public override string Ident => "tf2";
	public override string Title => "Team Fortress 2";
	public override long AppId => 440;
	// MvM robot voices live in separate sound banks outside the base game manifest.
	private protected override IEnumerable<string> AdditionalSoundScripts => ["scripts/game_sounds_vo_mvm.txt", "scripts/game_sounds_vo_mvm_mighty.txt"];

	protected override string WeaponScriptPrefix => "scripts/tf_weapon_";
	protected override string WeaponScriptKey => "E2NcUkG2";
	private protected override (string Title, int? Capacity) AmmoDefaults( string ammo ) =>
		ammo == "TF_AMMO_PRIMARY" ? ("Primary Ammo", 200) : base.AmmoDefaults( ammo );

	internal override void PlayNpcEvent( Sandbox.Npcs.BaseNpc npc, SourceModelSequenceData sequence, SourceModelSequenceData.Event evt, AnimationPlayer player )
	{
		if ( evt.Id == 7001 && npc is Character actor ) actor.PlayFootstep( evt.Options == "left" );
	}
}
