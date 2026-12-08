using Sandbox;
using System;

namespace UnrealEngine2.Base;

internal sealed class TextureAnimationFrame : GameObjectSystem<TextureAnimationFrame>
{
	// Materials with the same timing share a counter, including copies used by layered shaders.
	static readonly object sync = new();
	static volatile Vector2[] intervals = [];
	uint[] frames = [];
	float[] elapsed = [];
	GpuBuffer<uint> buffer;
	ulong lastFrame = ulong.MaxValue;

	public static int Register( float minRate, float maxRate )
	{
		var interval = maxRate == 0 ? Vector2.Zero : new Vector2( 1 / maxRate.Clamp( 0.1f, 100 ), 1 / minRate.Clamp( 0.1f, 100 ) );
		lock ( sync )
		{
			int index = Array.IndexOf( intervals, interval );
			if ( index >= 0 ) return index;
			index = intervals.Length;
			intervals = [.. intervals, interval];
			return index;
		}
	}

	public TextureAnimationFrame( Scene scene ) : base( scene )
	{
		if ( !Application.IsDedicatedServer )
			Listen( Stage.PrepareRender, 0, Update, "Animated textures" );
	}

	void Update()
	{
		var rates = intervals;
		bool resized = rates.Length != frames.Length;
		var frame = Application.FrameCount;
		if ( !Graphics.IsAvailable || rates.Length == 0 || (!resized && lastFrame == frame) ) return;
		if ( resized )
		{
			Array.Resize( ref frames, rates.Length );
			Array.Resize( ref elapsed, rates.Length );
			buffer?.Dispose();
			buffer = new( rates.Length );
			Scene.RenderAttributes.Set( "UE2TextureFrames", buffer );
			Scene.RenderAttributes.Set( "UE2FrameClockCount", rates.Length );
		}

		bool changed = resized;
		if ( lastFrame != frame )
		{
			lastFrame = frame;
			for ( int i = 0; i < rates.Length; i++ )
			{
				var interval = rates[i];
				if ( interval.x == 0 ) frames[i] = (uint)frame;
				else
				{
					elapsed[i] += Time.Delta;
					if ( elapsed[i] < interval.x ) continue;
					// Advance once, retaining at most one slow-frame interval after a hitch.
					elapsed[i] = (elapsed[i] - interval.y).Clamp( 0, interval.y );
					frames[i]++;
				}
				changed = true;
			}
		}
		if ( changed ) buffer.SetData( frames.AsSpan() );
	}

	public override void Dispose()
	{
		buffer?.Dispose();
		base.Dispose();
	}
}
