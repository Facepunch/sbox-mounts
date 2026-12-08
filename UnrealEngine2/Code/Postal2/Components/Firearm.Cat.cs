using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public partial class Firearm
{
	[Property] public GameObject CatProjectilePrefab { get; set; }
	[Property] public string CatFireSoundPath { get; set; }

	protected virtual int AlternateCatShotCost => 1;

	[Rpc.Host( NetFlags.OwnerOnly )]
	protected void FireCatShot( bool alternate = false ) => ConsumeCatShot( alternate );

	protected void ConsumeCatShot( bool alternate )
	{
		if ( !IsActive ) return;
		// A client can fire again before the final shot's detach has reached it.
		int cost = alternate && CatShotsLeft >= AlternateCatShotCost ? AlternateCatShotCost : 1;
		PlayCatShot( CatAttached ? CatCapacity - CatShotsLeft + cost : 0, alternate );
		if ( !CatAttached ) return;
		// A single remaining shell keeps the silencer even on guns that fire two at a time.
		CatShotsLeft = Ammo1 > 0 || Clip1 > 0 ? CatShotsLeft - cost : 0;
		if ( CatAttached ) return;

		var aim = AimRay;
		var player = Holder as PlayerController;
		float radius = player?.BodyRadius ?? 0;
		var projectile = CatProjectilePrefab.Clone( aim.Project( 1.5f * radius ) + Vector3.Up * radius, Rotation.LookAt( aim.Forward ) );
		projectile.GetComponent<CatProjectile>().Launch( Attacker, player?.Velocity ?? Vector3.Zero, CatLauncher.FireMode.Cat );
		projectile.NetworkSpawn();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void PlayCatShot( int shot, bool alternate )
	{
		PostWeaponEvent( WeaponEvents.Attack );
		if ( Application.IsDedicatedServer ) return;
		if ( alternate && WeaponModel is FirearmView view )
		{
			view.Cat?.Animation.Parameters.TryTrigger( "b_attack" );
			view.DoMuzzleEffect();
		}
		else WeaponModel?.OnAttack();
		if ( shot == 0 ) { PlayAttackSound(); return; }
		if ( CatFireSoundPath is not null && SoundFile.Load( CatFireSoundPath ) is { } sample && Sound.PlayFile( sample, pitch: AttackSound.Pitch.Min + 0.03f * shot ) is { } sound && sound.IsValid() )
		{
			sound.Position = WorldPosition;
			sound.SpacialBlend = Network.IsOwner ? 0 : 1;
		}
	}
}
