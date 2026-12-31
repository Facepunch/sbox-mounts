using System;
using Sandbox;

namespace ShadowsOfTheEmpire;

internal sealed partial class RaceRivals
{
	// Audio IDs 1,2,3,29,74. Handles and transient effects belong to
	// this race. The mounted DATA17 bank owns the eight Expl frames.
	readonly SoundHandle[] motors = new SoundHandle[11];
	SoundEvent engine;
	internal Action<int,float,Vector3> Cue;
	SwoopAssets effects;
	struct Burst
	{
		internal ModelRenderer Render;
		internal float Life;
	}
	Burst[] flashes;
	int cursor, seed;
	float Roll()
	{
		seed = unchecked( seed * 1103515245 + 12345 );
		return MathF.Abs( (float)seed ) / 2147483648f;
	}

	void StopMotor( int i )
	{
		motors[i]?.Stop();
		motors[i] = null;
	}
	void Motor( int i, Vector3 player )
	{
		ref var r = ref riders[i];
		float dot = r.Forward.Dot( (r.Position - player).Normal );
		float pitch = ((r.Drive - .225f) * .2f + (r.Leaving ? 2.8f : 1.8f) - dot * .5f) * .25f;
		if ( motors[i]?.IsPlaying != true )
		{
			engine ??= Snowspeeder.SoundFor( "badbike" );
			if ( engine == null ) return;
			engine.MinDistance = 5 * Units;
			engine.Distance = 75 * Units;
			motors[i] = Sound.Play( engine, bikes[i].WorldPosition );
		}
		if ( motors[i] == null ) return;
		motors[i].Pitch = pitch;
		motors[i].Position = bikes[i].WorldPosition;
	}
	void Bump( int i ) => Emit( i, 3, (.25f + .75f * Roll()) * .25f );
	void Scream( int i ) => Emit( i, 74, (.9f + .2f * Roll()) * .25f );
	void Clash( int i ) => Emit( i, 1, .5f + 3.5f * Roll() );
	void Emit( int i, int id, float pitch ) => Cue?.Invoke( id, pitch, bikes[i].WorldPosition );
	void Explode( int slot )
	{
		Emit( slot, 29, (.7f + .3f * Roll()) * .25f );
		for ( int j = 0; j < 3; ++j ) Flash( slot, .5f );
	}
	void Flash( int slot, float spread )
	{
		var position = riders[slot].Position + new Vector3( Roll() - .5f, Roll() - .5f, Roll() - .5f ) * spread;
		float size = 3 + Roll();
		if ( effects?.Explosion == null ) effects = SwoopAssets.Current();
		if ( effects?.Explosion == null ) return;
		flashes ??= new Burst[21];
		ref var fx = ref flashes[cursor];
		cursor = (cursor + 1) % flashes.Length;
		if ( !fx.Render.IsValid() )
		{
			var obj = new GameObject( bikes[slot].Parent, true, "Bike Expl" );
			obj.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			fx.Render = obj.AddComponent<ModelRenderer>();
		}
		fx.Render.Model = effects.Explosion[^1];
		fx.Render.LocalPosition = position * Units;
		fx.Render.LocalScale = Vector3.One * size;
		fx.Render.Enabled = true;
		fx.Life = .05f * effects.Explosion.Length;
	}
	void AdvanceEffects( float dt )
	{
		if ( flashes == null ) return;
		var camera = bikes[0].Scene.Camera;
		for ( int j = 0; j < flashes.Length; ++j )
		{
			ref var fx = ref flashes[j];
			if ( !fx.Render.IsValid() || !fx.Render.Enabled ) continue;
			if ( (fx.Life -= dt) <= 0 || effects?.Explosion == null ) { fx.Render.Enabled = false; continue; }
			fx.Render.Model = effects.Explosion[Math.Min( effects.Explosion.Length - 1, (int)(fx.Life / .05f) )];
			if ( camera.IsValid() ) fx.Render.WorldRotation = Rotation.LookAt( camera.WorldPosition - fx.Render.WorldPosition ) * Rotation.FromYaw( -90 );
		}
	}
	internal void Silence()
	{
		for ( int i = 1; i < 11; ++i ) StopMotor( i );
	}
	internal void Dispose()
	{
		Silence();
		if ( flashes != null )
			foreach ( var fx in flashes ) if ( fx.Render.IsValid() ) fx.Render.GameObject.Destroy();
		flashes = null;
		effects = null;
		engine = null;
		Cue = null;
	}
}

// PC 46F8A0 owns eight simultaneous effect voices. Keep contact calls
// separate, including multiple overlaps during the same simulation tick.
internal sealed class RaceAudio
{
	struct Voice
	{
		internal SoundHandle Handle;
		internal int Id;
		internal float Gain;
	}
	readonly Voice[] voices = new Voice[8];
	readonly SoundEvent[] events = new SoundEvent[4];
	int active;

	// 46F91B and 4AA6E0. Convert DirectSound hundredths of a dB to amplitude.
	internal static float Gain( int volume )
	{
		if ( volume <= 10 ) return 0;
		float v = volume / 32700f;
		float mix = volume > 16350 ? .7f * v + .3f : volume > 3270 ? .625f * v + .3375f : 4 * v;
		return MathF.Pow( 10, (Math.Clamp( mix, 0, 1 ) - 1) * 2 );
	}

	internal void Play( int id, float pitch, Vector3 position )
	{
		var (index, name, volume) = id switch
		{
			1 => (0, "atst_2", 25000), 3 => (1, "bikehit2", 25000),
			74 => (2, "trprdie4", 32700), 29 => (3, "ex-lrg1", 32000),
			_ => (-1, "", 0)
		};
		if ( index < 0 ) return;
		int slot = -1;
		for ( int i = 0; i < voices.Length; ++i )
		{
			ref var voice = ref voices[i];
			if ( voice.Handle?.IsPlaying != true ) { if ( slot < 0 ) slot = i; continue; }
			// Flag 1 updates the playing sound in place at 46F9EA.
			if ( id == 1 && voice.Id == id )
			{
				voice.Handle.Pitch = pitch * 4;
				voice.Handle.Position = position;
				return;
			}
		}
		// All overlap calls have priority 6. First tied slot wins.
		if ( slot < 0 ) slot = 0;
		var cue = events[index] ??= Snowspeeder.SoundFor( name );
		if ( cue == null ) return;
		cue.MinDistance = 5 * PcMeshes.SwoopScale;
		cue.Distance = 75 * PcMeshes.SwoopScale;
		ref var selected = ref voices[slot];
		selected.Handle?.Stop();
		selected = new Voice { Id = id, Gain = Gain( volume ), Handle = Sound.Play( cue, position ) };
		if ( selected.Handle != null ) selected.Handle.Pitch = pitch * 4;
		Balance( true );
	}

	internal void Balance( bool changed = false )
	{
		if ( !changed && active == 0 ) return;
		float sum = 0;
		int count = 0;
		foreach ( ref var v in voices.AsSpan() )
		{
			if ( v.Handle?.IsPlaying != true ) { v = default; continue; }
			sum += v.Gain;
			++count;
		}
		if ( count == active && !changed ) return;
		active = count;
		// Sandbox sums simultaneous transients. Bound the mix without
		// changing any trigger, random draw or playback start time.
		foreach ( var v in voices )
			if ( v.Handle != null ) v.Handle.Volume = v.Gain / Math.Max( 1, sum );
	}

	internal void Stop()
	{
		for ( int i = 0; i < voices.Length; i++ )
		{
			voices[i].Handle?.Stop();
			voices[i] = default;
		}
		active = 0;
	}
}
