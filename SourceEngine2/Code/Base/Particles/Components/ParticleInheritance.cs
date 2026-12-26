using Sandbox;
using System;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleInheritance : ParticleController
{
	[Property] public ParticleEffect Source { get; set; }
	[Property] public bool Randomize { get; set; }
	[Property] public int Stride { get; set; } = 1;
	[Property] public bool Position { get; set; }
	[Property] public bool Anchor { get; set; }
	[Property] public bool FollowPosition { get; set; }
	[Property] public float VelocityScale { get; set; }
	[Property] public bool Orientation { get; set; }
	[Property] public float Size { get; set; }
	[Property] public float Tint { get; set; }

	IDisposable follow;
	int next;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		next = 0;
		// Parent and child post-step callbacks can run in either order.
		if ( FollowPosition )
			follow = Scene.AddHook( GameObjectSystem.Stage.FinishUpdate, 1, Follow, nameof( ParticleInheritance ), "Follow simulated parent particles" );
	}

	protected override void OnDisabled()
	{
		follow?.Dispose();
		follow = null;
		base.OnDisabled();
	}

	void Follow()
	{
		if ( !Source.IsValid() || Source.Particles.Count == 0 ) return;
		var parents = Source.Particles;
		var particles = ParticleEffect.Particles;
		for ( int i = 0; i < particles.Count; i++ )
			particles[i].Position = parents[i % parents.Count].Position;
	}

	protected override void OnParticleCreated( Particle p )
	{
		if ( !Source.IsValid() || Source.Particles.Count == 0 )
		{
			if ( Anchor ) p.Kill();
			return;
		}
		var particles = Source.Particles;
		var index = Randomize ? Random.Shared.Next( particles.Count ) : next % particles.Count;
		next = (index + Math.Max( 0, Stride )) % particles.Count;
		var from = particles[index];
		if ( Anchor ) p.StartPosition = p.Position += from.Position - WorldPosition;
		else if ( Position ) p.StartPosition = p.Position = from.Position;
		if ( VelocityScale != 0 ) p.Velocity = from.Velocity * VelocityScale;
		if ( Orientation ) p.StartAngles = p.Angles = from.Angles;
		if ( Size != 0 ) p.Size = p.StartScale = from.Size.x * Size;
		if ( Tint != 0 ) p.Color = from.Color * new Color( Tint, 1 );
	}
}
