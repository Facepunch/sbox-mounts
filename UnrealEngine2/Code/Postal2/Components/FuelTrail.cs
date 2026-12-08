using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed partial class FuelTrail : Component
{
	[Property] public GameObject MarkPrefab { get; set; }
	[Property] public float ContactRadius { get; set; }
	[Property] public float Spacing { get; set; }
	[Property] public float MaximumLength { get; set; }
	[Property] public GameObject StarterPrefab { get; set; }
	[Property] public float FlameSpeed { get; set; }
	[Property] public float Lifetime { get; set; }
	[Sync( SyncFlags.FromHost )] Vector3 extent { get; set; }
	[Sync( SyncFlags.FromHost )] TimeSince age { get; set; }
	[Sync( SyncFlags.FromHost )] float ignitionAge { get; set; } = -1;
	[Sync( SyncFlags.FromHost )] bool fromEnd { get; set; }
	[Property] public float FireHealth { get; set; }
	[Sync( SyncFlags.FromHost )] float extinguishedAt { get; set; } = -1;
	float cooling;
	FuelTrail previous, nextTrail;
	internal FluidPuddle Pool { get; set; }

	float BurnElapsed => extinguishedAt >= 0 ? BurnLifetime + age - extinguishedAt : age - ignitionAge;
	GameObject flame;
	ParticleEffect marks;
	int emitted;

	protected override void OnDestroy()
	{
		if ( flame.IsValid() ) flame.Destroy();
	}

	internal void Begin( GameObject owner, FuelTrail preceding = null )
	{
		attacker = owner;
		if ( preceding.IsValid() && preceding.ignitionAge < 0 && WorldPosition.Distance( preceding.WorldPosition + preceding.extent ) <= 200 * Units.InchesPerUnit )
		{
			previous = preceding;
			preceding.nextTrail = this;
		}
		age = 0;
	}

	internal void Ignite( Vector3 position )
	{
		if ( ignitionAge >= 0 ) return;
		fromEnd = position.DistanceSquared( WorldPosition + extent ) < position.DistanceSquared( WorldPosition );
		ignitionAge = age;
	}

	internal bool CanLight( Vector3 point, float radius )
	{
		if ( ignitionAge >= 0 ) return false;
		var direction = extent.Normal;
		var offset = point - WorldPosition;
		offset -= direction * offset.Dot( direction ).Clamp( 0, extent.Length );
		float reach = ContactRadius + radius;
		return System.MathF.Abs( offset.z ) <= reach && offset.WithZ( 0 ).LengthSquared <= reach * reach;
	}

	internal bool Extend( Vector3 position, Vector3 normal )
	{
		if ( ignitionAge >= 0 ) return false;
		var next = position - WorldPosition;
		if ( (next - extent).Length > 200 * Units.InchesPerUnit || next.Length >= MaximumLength ) return false;
		if ( WorldRotation.Up.Dot( normal ) < 0.75f + 3 * extent.Length / (4 * 1600 * Units.InchesPerUnit) ) return false;
		if ( extent.Length >= Spacing && next.Normal.Dot( extent.Normal ) < 0.97f ) return false;
		if ( next.Length > extent.Length ) extent = next;
		return true;
	}

	protected override void OnUpdate()
	{
		if ( ignitionAge >= 0 ? BurnElapsed >= BurnLifetime + FadeTime + WaitAfterFade : age >= Lifetime )
		{
			if ( Networking.IsHost ) GameObject.Destroy();
			return;
		}
		if ( Application.IsDedicatedServer ) return;
		if ( ignitionAge >= 0 )
		{
			float travelled = ((extinguishedAt >= 0 ? extinguishedAt : (float)age) - ignitionAge) * FlameSpeed;
			UpdateStreak( travelled, BurnElapsed );
			if ( extinguishedAt >= 0 || travelled >= extent.Length )
			{
				if ( flame.IsValid() ) flame.Destroy();
				return;
			}
			var offset = extent.Normal * travelled;
			var position = WorldPosition + (fromEnd ? extent - offset : offset);
			if ( !flame.IsValid() ) flame = StarterPrefab.Clone( position );
			else flame.WorldPosition = position;
			return;
		}
		if ( age >= Lifetime - 1 ) return;
		if ( !marks.IsValid() )
		{
			var visual = MarkPrefab.Clone( global::Transform.Zero, GameObject );
			visual.GetComponentInChildren<ParticleEmitter>().Enabled = false;
			marks = visual.GetComponentInChildren<ParticleEffect>();
			var angles = Rotation.LookAt( WorldRotation.Up ).Angles();
			marks.InitialPitch = angles.pitch;
			marks.InitialYaw = angles.yaw;
		}
		var length = extent.Length;
		while ( emitted < marks.MaxParticles && emitted * Spacing <= length )
		{
			marks.Lifetime = Lifetime - 1 - age;
			marks.Emit( WorldPosition + extent.Normal * (emitted * Spacing) );
			emitted++;
		}
	}
}
