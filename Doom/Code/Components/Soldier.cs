using Sandbox.Npcs;

namespace Doom;

public sealed class MonsterRifle : MonsterAttack
{
	public override void PrimaryAttack()
	{
		if ( Holder is Soldier soldier ) soldier.StartAttack( this );
	}
}

public class Soldier : Monster
{
	[Property, Range( 1, 35 )] public int WalkFrameTics { get; set; } = 8;
	[Property] public int FireFrameTics { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeUntil FiringUntil { get; set; }

	[Sync( SyncFlags.FromHost )] private bool AlternateFlash { get; set; }

	internal virtual void StartAttack( MonsterRifle rifle )
	{
		AlternateFlash = FireFrameTics == 4 && FiringUntil > 0 && !AlternateFlash;
		FiringUntil = 2 * FireFrameTics / 35f;
		rifle.Fire();
	}

	internal override int Frame( int tic, bool moving )
	{
		if ( PainUntil > 0 ) return 6;
		if ( FiringUntil > 0 ) return !AlternateFlash && FiringUntil > FireFrameTics / 35f ? 5 : 4;
		return moving ? tic / System.Math.Max( 1, WalkFrameTics ) % 4 : tic / 10 % 2;
	}

	[Property] public string DropPath { get; set; }

	protected override void DropItem()
	{
		if ( DropPath is null || PrefabFile.Load( DropPath ) is not { } prefab ) return;
		var ground = Scene.Trace.Ray( WorldPosition + Vector3.Up, WorldPosition + Vector3.Down * 131072f )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreDynamic().WithoutTags( "trigger" ).Run();
		var drop = GameObject.Clone( prefab, WorldTransform.WithPosition( ground.Hit ? ground.HitPosition : WorldPosition ) );
		if ( !drop.IsValid() ) return;
		if ( ground.GameObject.IsValid() && ground.GameObject.GetComponentInParent<MovableSector>().IsValid() )
		{
			drop.SetParent( ground.GameObject, true );
			if ( drop.GetComponent<BoxCollider>() is { } collider ) collider.Static = false;
		}
		if ( drop.GetComponent<AmmoPickup>() is { } ammo ) ammo.Amount /= 2;
		if ( drop.GetComponent<Weapon>() is { } weapon ) weapon.PickupAmmo /= 2;
		if ( Networking.IsActive ) drop.NetworkSpawn();
	}
}
