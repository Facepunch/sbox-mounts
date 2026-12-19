using System.Collections.Generic;
using System.Linq;
using Sandbox;
using System;

namespace SourceEngine2.CounterStrike2;

public sealed class Source2Liquid : Component
{
	private const float Length = 6.12f;
	private const float Gravity = 1440;
	private const float Stray = 6.5f;
	private const float Drag = 4;

	private Vector3 bob;
	private Vector3 previous;
	private float lastStep;

	protected override void OnPreRender()
	{
		if ( GetComponentInChildren<ModelRenderer>() is not { Model: { } model, SceneObject: { } scene } renderer )
			return;

		var skin = renderer.WorldTransform;
		if ( renderer is SkinnedModelRenderer skinned && skinned.TryGetBoneTransform( "molotov", out var bone ) )
			skin = bone.ToWorld( model.GetBoneTransform( "molotov" ).ToLocal( global::Transform.Zero ) );

		var view = GetComponent<Source2ViewModel>();
		var center = skin.Position;
		var axis = skin.Rotation.Up;
		var pivot = center + axis * 2.82f;
		var rest = pivot - axis * Length;

		if ( lastStep == 0 || bob.DistanceSquared( pivot ) > 64 * 64 )
			(bob, previous, lastStep) = (rest, rest, 1f / 64f);

		var step = MathF.Min( Time.Delta, 1f / 30f );
		if ( step > 0 )
		{
			var velocity = (bob - previous) * (step / lastStep) * MathF.Exp( -Drag * step );
			previous = bob;
			bob += velocity + Vector3.Down * Gravity * step * step;
			bob = Vector3.Lerp( bob, rest, 1 - MathF.Pow( 1 - 0.018f, step * 64 ) );
			bob = rest + (bob - rest).ClampLength( Stray );
			bob = pivot + (bob - pivot).Normal * Length;
			lastStep = step;
		}

		var up = (pivot - bob).Normal;
		scene.Attributes.Set( "LiquidOn", 1f );
		scene.Attributes.Set( "LiquidCenter", center );
		scene.Attributes.Set( "LiquidAxis", axis );
		scene.Attributes.Set( "LiquidGravity", -up );
		scene.Attributes.Set( "LiquidAgitation", MathF.Pow( Math.Clamp( 1 - up.z, 0, 1 ), 0.35f ) * 0.75f + 0.4f );
	}
}
