using Sandbox;
using Sandbox.Animation;
using System.Linq;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class VomitStream : Component, Component.IAnimationEvent
{
	internal record struct Settings( string Effect, float Speed, float Lift, float Variance );

	[Property] public SkinnedModelRenderer Head { get; set; }
	[Property] public GameObject Prefab { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float Lift { get; set; }
	[Property] public float Variance { get; set; }

	GameObject stream;
	ParticleEffect[] layers;

	void Component.IAnimationEvent.OnAnimationEvent( AnimationEvent data )
	{
		if ( Application.IsDedicatedServer || data is not Base.AnimationNotify notify ) return;
		if ( notify.Name == "Notify_StopPuking" ) Stop();
		else if ( notify.Name == "Notify_StartPuking" && !stream.IsValid() && Mouth( out var mouth ) )
		{
			stream = Prefab.Clone( mouth.Position );
			layers = stream.GetComponentsInChildren<ParticleEffect>().ToArray();
			UpdateStream( mouth );
		}
	}

	bool Mouth( out Transform mouth )
	{
		mouth = default;
		return Head.IsValid() && Head.TryGetBoneTransform( Head.Model.Bones.GetBone( "lower_lip" ), out mouth );
	}

	protected override void OnUpdate()
	{
		if ( !stream.IsValid() ) return;
		if ( Mouth( out var mouth ) ) UpdateStream( mouth );
		else Stop();
	}

	void UpdateStream( Transform mouth )
	{
		stream.WorldPosition = mouth.Position;
		Weapons.FluidPour.SetVelocity( layers, mouth.Rotation.Right * Speed + Vector3.Up * Lift, Variance );
	}

	void Stop()
	{
		if ( !stream.IsValid() ) return;
		foreach ( var emitter in stream.GetComponentsInChildren<ParticleEmitter>() ) emitter.Enabled = false;
		stream.GetOrAddComponent<TemporaryEffect>();
		stream = null;
		layers = null;
	}

	protected override void OnDisabled() => Stop();
}
