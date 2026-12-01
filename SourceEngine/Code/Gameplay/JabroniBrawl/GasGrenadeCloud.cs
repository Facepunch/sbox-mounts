using System;

namespace Source1.JabroniBrawl;

public abstract class GasGrenadeCloud : ThrownGrenade
{
	const float DamageInterval = 0.5f;

	[Sync( SyncFlags.FromHost )] protected TimeUntil CloudEnd { get; private set; }
	TimeUntil _nextDamage;
	bool _presented;
	bool _settled;

	internal bool ContactDetonation { get; set; }
	protected abstract float CloudDuration { get; }
	protected virtual bool FallsAfterBurst => false;
	bool Released => CloudEnd.Absolute > 0;
	protected override float Lifetime => Released ? float.PositiveInfinity : base.Lifetime;

	internal override SceneTrace FlightHull( SceneTrace trace ) => Released ? trace : base.FlightHull( trace );

	protected override void OnContact( SceneTraceResult contact )
	{
		if ( Released )
		{
			Velocity -= contact.Normal * MathF.Min( Velocity.Dot( contact.Normal ), 0 );
			WorldPosition = contact.EndPosition + contact.Normal * 0.03125f;
			_settled = contact.Normal.z > 0.7f && Velocity.LengthSquared < 1;
		}
		else if ( ContactDetonation ) ReleaseGas( contact );
		else base.OnContact( contact );
	}

	protected override void Expire()
	{
		var ground = Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * 32 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "projectile", "trigger" ).Run();
		ReleaseGas( ground );
	}

	void ReleaseGas( SceneTraceResult surface )
	{
		if ( surface.Hit && !surface.StartedSolid ) WorldPosition = surface.EndPosition + surface.Normal * 0.6f;
		Velocity = Vector3.Zero;
		SpinRate = default;
		CloudEnd = CloudDuration;
		_nextDamage = 0;
		PlayBurstSound( WorldPosition );
	}

	protected override bool Simulate()
	{
		if ( !Released ) return true;
		if ( CloudEnd <= 0 )
		{
			GameObject.Destroy();
			return false;
		}

		UpdateCloud();
		if ( _nextDamage <= 0 )
		{
			_nextDamage = DamageInterval;
			DamageCloud();
		}
		return FallsAfterBurst && !_settled;
	}

	protected virtual void UpdateCloud() { }
	protected abstract void DamageCloud();

	protected override void OnUpdate()
	{
		if ( !Released )
		{
			base.OnUpdate();
			return;
		}
		if ( Application.IsDedicatedServer ) return;
		if ( !_presented )
		{
			_presented = true;
			Visual?.Destroy();
			PresentCloud();
		}
		UpdateCloudPresentation();
	}

	protected virtual void PresentCloud() { }
	protected virtual void UpdateCloudPresentation() { }

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayBurstSound( Vector3 position )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( ExplosionSound, MountName ) is { } sound )
			Sound.Play( sound, position );
	}
}
