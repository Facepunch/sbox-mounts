using Sandbox;
using Sandbox.Animation;
using System.Collections.Generic;

namespace UnrealEngine2.Base;

public sealed class AnimationEffects : Component, Component.IAnimationEvent
{
	[Property] public Dictionary<string, GameObject> Prefabs { get; set; } = new();
	readonly Dictionary<string, GameObject> active = new();

	void Component.IAnimationEvent.OnAnimationEvent( AnimationEvent data )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( data is AnimationDestroyEffect end )
		{
			Stop( end.Tag, end.ExpireParticles );
			return;
		}

		if ( data is not AnimationEffect start || !Prefabs.TryGetValue( start.EffectClass, out var prefab ) ) return;
		var socket = string.IsNullOrEmpty( start.Bone ) ? GameObject : start.Renderer.GetBoneObject( start.Bone );
		if ( !socket.IsValid() ) return;
		Stop( start.Tag, false );
		var transform = new Transform( start.Offset, Rotation.Identity, start.Scale );
		var effect = start.Attach ? prefab.Clone( transform, socket ) : prefab.Clone( socket.WorldTransform.ToWorld( transform ) );
		if ( start.Tag is not null ) active[start.Tag] = effect;
	}

	void Stop( string tag, bool expire )
	{
		if ( tag is null || !active.Remove( tag, out var effect ) || !effect.IsValid() ) return;
		if ( expire )
		{
			foreach ( var emitter in effect.GetComponentsInChildren<ParticleEmitter>() ) emitter.Enabled = false;
			effect.GetOrAddComponent<TemporaryEffect>();
		}
		else effect.Destroy();
	}
}
