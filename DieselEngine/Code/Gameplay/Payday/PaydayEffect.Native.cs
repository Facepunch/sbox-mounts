namespace Diesel;

public sealed partial class PaydayEffect
{
	sealed record NativeAtom( float StartTime, ParticleEffect Effect, PaydayParticleStack Stack, int Capacity );
	readonly List<NativeAtom> nativeAtoms = [];
	public int NativeParticleCount => nativeAtoms.Sum( a => a.Effect.IsValid() ? a.Effect.Particles.Count : 0 );
	public int NativeAtomCount => nativeAtoms.Count;
	int ParticleCost => particles.Sum( p => p.Cost ) + nativeAtoms.Sum( a => a.Capacity );

	bool SpawnNativeAtom( XmlNode atom )
	{
		if ( !definition.ParticlePlans.TryGetValue( atom, out var plan ) ) return false;
		if ( plan.Lifetime >= 0 && elapsed - N( atom, "start_time" ) >= plan.Lifetime ) return true;
		int count = (int)Math.Clamp( R( atom, "min_size", "max_size", 1 ), 0, 512 );
		count = Math.Min( count, Math.Min( Math.Clamp( ParticleLimit, 0, 2048 ) - ParticleCost,
			2048 - Scene.GetAllComponents<PaydayEffect>().Sum( e => e.ParticleCost ) ) );
		if ( count <= 0 ) return true;
		var mount = Sandbox.Mounting.Directory.Get( "payday" ) as PaydayMount;
		var go = new GameObject( GameObject, false, atom.Attribute( "name" ) ) { NetworkMode = NetworkMode.Never };
		go.Flags |= GameObjectFlags.NotSaved;
		try
		{
			var effect = go.AddComponent<ParticleEffect>();
			effect.MaxParticles = count;
			effect.Lifetime = plan.Lifetime < 0 ? float.MaxValue : Math.Max( .001f, plan.Lifetime );
			effect.ApplyColor = effect.ApplyAlpha = effect.ApplyShape = effect.ApplyRotation = false;
			var emitter = go.AddComponent<ParticleBoxEmitter>();
			emitter.Burst = count; emitter.Rate = 0; emitter.Duration = 0; emitter.Loop = false;
			var stack = go.AddComponent<PaydayParticleStack>();
			stack.Plan = plan; stack.InheritedVelocity = inheritedVelocity;
			stack.AtomAge = elapsed - N( atom, "start_time" );
			var renderer = go.AddComponent<ParticleSpriteRenderer>();
			renderer.Sprite = mount.EffectParticleSprite( plan );
			var texture = renderer.Sprite.Animations[0].Frames[0].Texture;
			stack.SpriteAspect = plan.FrameOffsets.Length == 0 ? (float)texture.Width / Math.Max( 1, texture.Height ) : 1;
			renderer.PlaybackSpeed = 0;
			renderer.Additive = plan.Additive;
			renderer.Lighting = false; renderer.Shadows = false; renderer.Opaque = false;
			renderer.Alignment = ParticleSpriteRenderer.BillboardAlignment.LookAtCamera;
			nativeAtoms.Add( new( N( atom, "start_time" ), effect, stack, count ) );
			go.Enabled = true;
			return true;
		}
		catch
		{
			go.Destroy();
			throw;
		}
	}

	void UpdateNativeAtoms()
	{
		for ( int i = nativeAtoms.Count - 1; i >= 0; i-- )
		{
			var native = nativeAtoms[i];
			float age = elapsed - native.StartTime;
			if ( !native.Effect.IsValid() || native.Stack.Plan.Lifetime >= 0 && age >= native.Stack.Plan.Lifetime )
			{
				if ( native.Effect.IsValid() ) native.Effect.GameObject.Destroy();
				nativeAtoms.RemoveAt( i );
			}
			else native.Stack.AtomAge = age;
		}
	}

	void ClearNativeAtoms()
	{
		foreach ( var native in nativeAtoms )
			if ( native.Effect.IsValid() ) native.Effect.GameObject.Destroy();
		nativeAtoms.Clear();
	}
}
