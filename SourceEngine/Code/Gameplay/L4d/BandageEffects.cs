using Sandbox.Animation;

namespace Source1.L4d;

public sealed class BandageEffects : Component, Component.IAnimationEvent
{
	internal FirstAidKit Kit { get; set; }
	readonly List<Wrap> wraps = [];

	protected override void OnAwake() => Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;

	sealed record Wrap( BandageEvent Event, GameObject Effect, ParticleEmitter Emitter, TimeSince Started );

	void Component.IAnimationEvent.OnAnimationEvent( AnimationEvent data )
	{
		if ( !Kit.IsValid() || !Kit.TreatingSelf || data is not BandageEvent { Path.Length: > 1 } bandage || !data.Renderer.TryGetBoneTransform( bandage.Bone, out var limb ) ) return;
		var effect = MountedEffects.Spawn( bandage.Particle, limb, MountContent.OfWeapon( Kit ) );
		if ( !effect.IsValid() ) return;
		var emitter = effect.GetComponentInChildren<ParticleEmitter>();
		if ( !emitter.IsValid() || emitter.GameObject == effect ) { effect.Destroy(); return; }
		effect.GetComponent<ParticleEffect>().LocalSpace = 1;
		emitter.LocalPosition = bandage.Path[0];
		wraps.Add( new( bandage, effect, emitter, 0 ) );
	}

	protected override void OnUpdate()
	{
		if ( wraps.Count == 0 && (!Kit.IsValid() || !Kit.TreatingSelf) )
		{
			Destroy();
			return;
		}
		for ( int i = wraps.Count - 1; i >= 0; i-- )
		{
			var wrap = wraps[i];
			if ( !wrap.Effect.IsValid() ) { wraps.RemoveAt( i ); continue; }
			var ev = wrap.Event;
			if ( !ev.Renderer.TryGetBoneTransform( ev.Bone, out var limb ) ) continue;
			wrap.Effect.WorldTransform = limb;
			float sample = ((float)wrap.Started / ev.SampleInterval).Clamp( 0, ev.Path.Length - 1 );
			int index = (int)sample;
			wrap.Emitter.LocalPosition = Vector3.Lerp( ev.Path[index], ev.Path[System.Math.Min( index + 1, ev.Path.Length - 1 )], sample - index );
		}
	}

	protected override void OnDestroy()
	{
		foreach ( var wrap in wraps )
			if ( wrap.Effect.IsValid() ) wrap.Effect.Destroy();
	}
}
