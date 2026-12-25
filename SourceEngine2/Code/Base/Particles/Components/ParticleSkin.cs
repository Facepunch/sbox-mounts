using Sandbox;
using System;
using System.Collections.Generic;

namespace SourceEngine2.Base;

/// <summary>Emit bind-pose samples onto the character. The particle system tracks their bones from then on.</summary>
[Hide]
sealed class ParticleSkin : ParticleController
{
	[Property] public string[] Bones { get; set; }
	[Property] public Vector3[] Positions { get; set; }
	[Property] public int PerFrame { get; set; }
	[Property] public float Delay { get; set; }

	public Curve Width { get; private set; }
	public Color Tint { get; private set; }

	readonly List<Curve.Frame> widths = [];
	readonly Dictionary<string, (BoneCollection.Bone Bone, Transform BindPose)> bindings = new( StringComparer.OrdinalIgnoreCase );
	SkinnedModelRenderer renderer;
	int next;
	float elapsed;

	// A game can supply the corresponding rest transforms when playing on a different rig.
	internal void BindBone( string name, BoneCollection.Bone bone, Transform rest ) => bindings[name] = (bone, rest);

	protected override void OnEnabled()
	{
		base.OnEnabled();
		renderer = GetComponentInParent<SkinnedModelRenderer>( true );
		next = 0;
		elapsed = 0;
	}

	protected override void OnBeforeStep( float delta )
	{
		if ( delta <= 0 || next >= Positions.Length ) return;
		elapsed += delta;
		if ( elapsed < Delay ) return;

		var end = PerFrame > 0 ? Math.Min( next + PerFrame, Positions.Length ) : Positions.Length;
		for ( ; next < end && !ParticleEffect.IsFull; next++ )
		{
			var point = Positions[next];
			var name = Bones[next];
			if ( name is not null && renderer.IsValid() && renderer.Model.IsValid() && !bindings.ContainsKey( name ) )
			{
				var bone = renderer.Model.Bones.GetBone( name );
				BindBone( name, bone, bone is null ? default : renderer.Model.GetBoneTransform( bone.Index ) );
			}
			if ( name is not null && renderer.IsValid() && bindings.TryGetValue( name, out var binding )
				&& binding.Bone is { } attached && renderer.TryGetBoneTransform( attached, out var pose ) )
			{
				var local = binding.BindPose.PointToLocal( point );
				ParticleEffect.Emit( pose.PointToWorld( local ), 0, renderer, attached.Index );
			}
			else
			{
				var root = renderer.IsValid() ? renderer.WorldTransform : WorldTransform;
				ParticleEffect.Emit( root.PointToWorld( point ), 0 );
			}
		}
	}

	protected override void OnAfterStep( float delta )
	{
		// Share one profile between the rope layers. Transparent endpoints separate adjacent strips.
		var points = ParticleEffect.Particles;
		if ( points.Count < 2 ) return;
		widths.Clear();
		Tint = Color.Transparent;
		for ( int i = 0; i < points.Count; i++ )
		{
			var p = points[i];
			if ( p.Alpha > Tint.a ) Tint = p.Color.WithAlpha( p.Alpha );
			widths.Add( new Curve.Frame( i / (float)(points.Count - 1), p.Size.x * p.Alpha ) { Mode = Curve.HandleMode.Linear } );
		}
		Width = new Curve( widths );
	}
}
