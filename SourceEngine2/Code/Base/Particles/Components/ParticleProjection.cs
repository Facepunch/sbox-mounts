using Sandbox;
using System.Collections.Generic;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleProjection : ParticleController
{
	[Property] public List<DecalDefinition> Decals { get; set; }
	[Property] public Vector2 Depth { get; set; }
	[Property] public bool AlignToNormal { get; set; }

	readonly List<Decal> projections = [];

	protected override void OnAfterStep( float delta )
	{
		var particles = ParticleEffect.Particles;
		for ( int i = 0; i < particles.Count; i++ )
		{
			if ( i == projections.Count )
			{
				var go = new GameObject( GameObject, false, "Projection" ) { Flags = GameObjectFlags.Hidden | GameObjectFlags.NotSaved };
				var decal = go.AddComponent<Decal>();
				decal.Decals = Decals;
				decal.Depth = Depth.y - Depth.x;
				decal.Rotation = 0;
				projections.Add( decal );
			}

			var p = particles[i];
			var projection = projections[i];
			var normal = AlignToNormal ? p.Angles.Forward : Vector3.Up;
			projection.WorldPosition = p.Position + normal * ((Depth.x + Depth.y) * 0.5f);
			projection.WorldRotation = Rotation.LookAt( -normal, Vector3.Forward ) * Rotation.FromRoll( p.Angles.roll );
			projection.Size = new( p.Size.x, p.Size.y );
			projection.ColorTint = p.Color.WithAlpha( p.Alpha );
			projection.GameObject.Enabled = true;
		}
		for ( int i = particles.Count; i < projections.Count; i++ )
			projections[i].GameObject.Enabled = false;
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		foreach ( var projection in projections )
			if ( projection.IsValid() ) projection.GameObject.Destroy();
		projections.Clear();
	}
}
