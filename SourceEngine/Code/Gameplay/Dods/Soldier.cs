using Sandbox.Npcs;

namespace Source1.Dods;

[Title( "DoD:S Soldier" )]
public sealed class Soldier : CombatNpc, INpcPart
{
	[Property] public GameObject Sidearm { get; set; }

	protected override Sandbox.Npcs.Schedules.BaseSchedule SelectSchedule()
	{
		if ( Weapon is BipodGun { Clip1: 0, Deployed: false } mg && mg.CanSecondaryAttack() )
		{
			mg.FireSecondary();
			if ( !mg.Deployed && Sidearm.IsValid() && Inventory.Pickup( Sidearm ) is BaseCombatWeapon pistol )
				Inventory.Switch( pistol );
		}
		if ( Weapon is RocketLauncher launcher && launcher.Shouldered != Senses.FindBestTarget().IsValid() )
			launcher.FireSecondary();
		return base.SelectSchedule();
	}

	void INpcPart.OnNpcHurt( Component.IDamageable.DamageEvent damage )
	{
		if ( Health > 0 ) PlayPain( damage.DamageInfo.Tags, false );
	}

	void INpcPart.OnNpcDeath( Component.IDamageable.DeathEvent death ) => PlayPain( death.DamageInfo.Tags, true );

	void PlayPain( TagSet tags, bool died )
	{
		var heavy = tags.Has( DamageTags.Melee ) || tags.Has( DamageTags.Explosion );
		var name = heavy ? (died ? "Player.MegaPain" : "Player.MajorPain")
			: died && tags.Has( DamageTags.Headshot ) ? "Player.DeathHeadShot" : "Player.MinorPain";
		PlayVoice( name, WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayVoice( string name, Vector3 position )
	{
		if ( Sounds.Sound( name, "dods" ) is { } sound ) Sound.Play( sound, position );
	}
}
