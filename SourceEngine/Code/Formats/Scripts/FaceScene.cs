using System;
using System.Text;

namespace Source1;

/// <summary>Faceposer events carried by a version 4 binary VCD in scenes.image.</summary>
internal sealed class FaceScene
{
	internal record struct Key( float Time, float Value, ushort Curve );
	internal sealed record Track( string Controller, float Min, float Max, Key[] Magnitude, Key[] Balance )
	{
		internal string Right { get; } = Balance is null ? null : "right_" + Controller;
		internal string Left { get; } = Balance is null ? null : "left_" + Controller;
	}
	internal sealed record Event( int Type, float Start, float End, string Parameter, string Setting, Key[] Ramp, List<Track> Tracks );
	internal List<Event> Events { get; } = [];
	internal float Duration { get; private set; }
	internal float LoopEnd { get; private set; }
	internal float LoopStart { get; private set; }
	internal Key[] Ramp { get; private set; }
	internal float SpeechStart { get; private set; }
	internal bool IgnorePhonemes { get; private set; }

	internal float PlaybackTime( float age ) => LoopEnd > LoopStart && age >= LoopEnd
		? LoopStart + (age - LoopEnd) % (LoopEnd - LoopStart) : age;

	// The default Faceposer spline normalizes each neighbour's time span to the current interval.
	internal static float Sample( Key[] keys, float time, float duration, float edge )
	{
		if ( keys.Length == 0 ) return edge;
		int end = 0;
		while ( end < keys.Length && keys[end].Time <= time ) end++;
		Key At( int index ) => index < 0 ? new( 0, edge, 0 ) : index >= keys.Length ? new( duration, edge, 0 ) : keys[index];
		var a = At( end - 2 );
		var b = At( end - 1 );
		var c = At( end );
		var d = At( end + 1 );
		float dt = c.Time - b.Time;
		if ( dt <= 0 ) return b.Value;
		float t = Math.Clamp( (time - b.Time) / dt, 0, 1 );
		float before = a.Time == b.Time ? a.Value : b.Value + (a.Value - b.Value) * dt / (b.Time - a.Time);
		float after = d.Time == c.Time ? d.Value : c.Value + (d.Value - c.Value) * dt / (d.Time - c.Time);
		return Math.Clamp( b.Value + 0.5f * t * (c.Value - before + t * (2 * before - 5 * b.Value + 4 * c.Value - after
			+ t * (3 * (b.Value - c.Value) + after - before))), 0, 1 );
	}

	internal static FaceScene Read( Stream stream, Func<int, string> name )
	{
		using var r = new BinaryReader( stream, Encoding.UTF8, leaveOpen: true );
		if ( r.ReadUInt32() != 0x64637662 || r.ReadByte() != 4 ) return null;
		r.ReadUInt32();
		var scene = new FaceScene();
		string Text() => name( r.ReadUInt16() );
		void Skip( int bytes ) => stream.Position += bytes;
		Key[] Keys( int count, bool typed )
		{
			var keys = new Key[count];
			for ( int i = 0; i < count; i++ )
				keys[i] = new( r.ReadSingle(), r.ReadByte() / 255f, typed ? r.ReadUInt16() : (ushort)0 );
			return keys;
		}
		Event ReadEvent()
		{
			int type = r.ReadByte();
			Text();
			float start = r.ReadSingle(), end = r.ReadSingle();
			var parameter = Text();
			var setting = Text();
			Text();
			var ramp = Keys( r.ReadByte(), false );
			bool active = (r.ReadByte() & 8) != 0;
			Skip( 4 );
			// Relative, timing, playback and shifted absolute tags.
			Skip( 3 * r.ReadByte() );
			Skip( 3 * r.ReadByte() );
			Skip( 4 * r.ReadByte() );
			Skip( 4 * r.ReadByte() );
			if ( type == 6 ) Skip( 4 );
			if ( r.ReadByte() == 1 ) Skip( 4 );
			var tracks = new List<Track>();
			int count = r.ReadByte();
			for ( int i = 0; i < count; i++ )
			{
				var control = Text();
				int flags = r.ReadByte();
				float min = r.ReadSingle(), max = r.ReadSingle();
				var magnitude = Keys( r.ReadUInt16(), true );
				var balance = (flags & 2) != 0 ? Keys( r.ReadUInt16(), true ) : null;
				if ( (flags & 1) != 0 ) tracks.Add( new( control, min, max, magnitude, balance ) );
			}
			if ( type == 12 ) Skip( 1 );
			if ( type == 5 ) Skip( 4 );
			return active ? new( type, start, end, parameter, setting, ramp, tracks ) : null;
		}
		void ReadEvents( List<Event> events )
		{
			int count = r.ReadByte();
			for ( int i = 0; i < count; i++ )
				if ( ReadEvent() is { } e ) events.Add( e );
		}
		ReadEvents( scene.Events );
		int actors = r.ReadByte();
		for ( int i = 0; i < actors; i++ )
		{
			Text();
			int channels = r.ReadByte();
			var actor = new List<Event>();
			for ( int j = 0; j < channels; j++ )
			{
				Text();
				var channel = new List<Event>();
				ReadEvents( channel );
				if ( r.ReadByte() != 0 ) actor.AddRange( channel );
			}
			if ( r.ReadByte() != 0 ) scene.Events.AddRange( actor );
		}
		scene.Ramp = Keys( r.ReadByte(), false );
		scene.IgnorePhonemes = r.ReadByte() != 0;
		foreach ( var e in scene.Events )
		{
			if ( e.Type == 5 ) scene.SpeechStart = e.Start;
			scene.Duration = MathF.Max( scene.Duration, MathF.Max( e.Start, e.End ) );
			if ( e.Type == 12 && float.TryParse( e.Parameter, System.Globalization.CultureInfo.InvariantCulture, out var loop ) )
				(scene.LoopStart, scene.LoopEnd) = (loop, e.Start);
		}
		return scene;
	}
}
