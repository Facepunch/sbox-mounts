using GoldSrc.HalfLife;

namespace GoldSrc.Ricochet;

[Hide]
public sealed class Disc : NpcProjectile
{
	internal const float Speed = 1000;
	internal BaseInventoryComponent Inventory;
	internal BaseAmmoResource Ammo;
	internal int Cost;
	int _bounces;
	TimeUntil _nextTurn, _nextHit;
	GameObject _lastHit;

	// Open sandbox maps can have no enclosing walls to bounce the disc back.
	internal override float Lifetime => 15;
	internal override GameObject CollisionOwner => Age < 0.2f ? Shooter : null;

	internal override void Guide()
	{
		if ( !Shooter.IsValid() || _bounces > 7 || Velocity == Vector3.Zero )
		{
			GameObject.Destroy();
			return;
		}

		if ( _bounces < 3 || _nextTurn > 0 ) return;
		_nextTurn = 0.1f;
		Velocity = (Npc.TargetHullCenter( Shooter ) - WorldPosition).Normal * Speed;
	}

	internal override SceneTrace FlightTrace( Vector3 start, Vector3 end )
	{
		var trace = Scene.Trace.Ray( start, end ).Size( 8 ).WithoutTags( "trigger" );
		return _nextHit > 0 && _lastHit.IsValid() ? trace.IgnoreGameObjectHierarchy( _lastHit ) : trace;
	}

	internal override void HandleContact( SceneTraceResult hit )
	{
		var player = hit.GameObject?.GetComponentInParent<PlayerController>();
		var actor = player?.GameObject ?? hit.GameObject?.GetComponentInParent<Sandbox.Npcs.BaseNpc>()?.GameObject;
		if ( actor.IsValid() )
		{
			if ( actor == Shooter )
			{
				ModelMount?.NpcAudio.Emit( "items/gunpickup2.wav", WorldPosition );
				GameObject.Destroy();
				return;
			}

			if ( Damage > 0 ) DamageVictim( actor.GetComponent<IDamageable>(), hit.EndPosition, hit.Hitbox );
			else if ( actor.GetComponent<Rigidbody>() is { } body ) body.Velocity = Velocity.Normal * 1200;
			_lastHit = actor;
			_nextHit = Damage > 0 ? 0.5f : 2;
			WorldPosition = hit.EndPosition;
			return;
		}

		WorldPosition = hit.EndPosition + hit.Normal * 0.1f;
		Velocity -= 2 * Velocity.Dot( hit.Normal ) * hit.Normal;
		_bounces++;
		ModelMount?.NpcAudio.Emit( "weapons/xbow_hit", WorldPosition );
	}

	protected override void OnDestroy()
	{
		if ( Networking.IsHost && Inventory.IsValid() && Cost > 0 ) Inventory.GiveAmmo( Ammo, Cost );
		base.OnDestroy();
	}
}
