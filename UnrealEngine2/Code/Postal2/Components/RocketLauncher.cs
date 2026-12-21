using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public abstract class RocketLauncher : CatWeapon
{
	[Property] public Vector3 Offset { get; set; }

	[Property] public string SeekerSoundPath { get; set; }
	[Property] public float TraceDistance { get; set; }
	[Sync( SyncFlags.FromHost )] protected bool ShowLock { get; set; }

	GameObject target;
	Vector3 projected;
	TimeSince lastLock;
	protected (GameObject Target, Vector3 Point) CurrentLock => (target, projected);

	[Rpc.Broadcast( NetFlags.HostOnly )]
	protected void PlaySeekerSound()
	{
		if ( !Application.IsDedicatedServer ) PlayHolderSound( SoundFile.Load( SeekerSoundPath ) );
	}

	protected void ClearTarget()
	{
		target = null;
		ShowLock = false;
	}

	protected override void OnHolstered()
	{
		if ( Networking.IsHost ) ClearTarget();
		base.OnHolstered();
	}
	protected void Track( Vector3 aim )
	{
		var hit = BulletTrace( new Ray( AimRay.Position, aim ), TraceDistance, 0 ).Run();
		projected = hit.EndPosition;
		if ( SeekingRocket.TargetFor( hit.GameObject, Attacker ) is { } pawn )
		{
			target = pawn;
			lastLock = 0;
		}
		else if ( lastLock > 1 ) target = null;
		ShowLock = target.IsValid();
	}

	protected override Color CurrentCrosshairTint => ShowLock ? CrosshairTint.WithAlpha( 1 ) : CrosshairTint;

	protected bool LaunchRocket( GameObject prefab, Vector3 direction, float charge, bool left = false, (GameObject Target, Vector3 Point)? locked = null )
	{
		var rotation = Rotation.LookAt( direction );
		var position = AimRay.Position + rotation * (left ? Offset.WithY( -Offset.y ) : Offset);
		if ( !HasProjectileClearance( position ) ) return false;

		var rocket = prefab.Clone( position, rotation );
		var flight = rocket.GetComponent<Rocket>();
		flight.Attacker = Attacker;
		if ( flight is SeekingRocket seeker )
		{
			var guidance = locked ?? CurrentLock;
			seeker.Acquire( guidance.Target, guidance.Point );
		}
		flight.Launch( Holder is PlayerController owner ? owner.Velocity : Vector3.Zero, charge );
		rocket.NetworkSpawn();
		return true;
	}
}
