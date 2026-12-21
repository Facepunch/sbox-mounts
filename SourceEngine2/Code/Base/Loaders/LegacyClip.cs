using Sandbox;
using Sandbox.Animation;
using SourceEngine2.Formats;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.Base;

static class LegacyClip
{
	public static Clip Create( Skeleton rig, string path, KV key, KV data, KV animation )
	{
		var clip = Clip.Builder;
		clip.Skeleton = rig;
		var fps = Convert.ToSingle( animation["fps"] );
		clip.IsAdditive = (animation["m_flags"] as KV)?.GetValueOrDefault( "m_bDelta" ) is true;
		var frames = (KV)animation["m_pData"];
		int count = Convert.ToInt32( frames["m_nFrames"] );
		if ( count <= 0 || (long)count * rig.BoneCount > 4 * 1024 * 1024 )
			throw new InvalidDataException( $"Invalid animation dimensions in {path}" );

		// Zero-rate sequences hold the first pose even when the file stores extra frames.
		if ( fps == 0 ) count = 1;
		else clip.FrameRate = fps;

		var bones = rig.Bones.ToDictionary( b => b.Name, b => b.Index, StringComparer.OrdinalIgnoreCase );
		var morphs = new Dictionary<string, float[]>( StringComparer.OrdinalIgnoreCase );
		var channels = key.Items( "m_dataChannelArray" );
		var decoders = data.Items( "m_decoderArray" );
		var segments = data.Items( "m_segmentArray" );
		var used = new Dictionary<int, AnimationSegment>();
		var blocks = frames.Items( "m_frameblockArray" ).Cast<KV>().Select( block =>
		{
			var range = block.Items( "m_segmentIndexArray" ).Select( item =>
			{
				int id = Convert.ToInt32( item );
				if ( used.TryGetValue( id, out var cached ) ) return cached;
				var segment = (KV)segments[id];
				var channel = (KV)channels[Convert.ToInt32( segment["m_nLocalChannel"] )];
				return used[id] = new AnimationSegment( (byte[])segment["m_container"], channel, decoders, bones, morphs, count );
			} ).ToArray();
			return (Start: Convert.ToInt32( block["m_nStartFrame"] ), End: Convert.ToInt32( block["m_nEndFrame"] ), Segments: range);
		} ).ToArray();

		var movements = animation.Items( "m_movementArray" ).Cast<KV>().Select( m =>
		{
			var position = m.Items( "position" );
			return (End: Convert.ToInt32( m["endframe"] ), Position: new Vector3( Convert.ToSingle( position[0] ),
				Convert.ToSingle( position[1] ), Convert.ToSingle( position[2] ) ), Angle: Convert.ToSingle( m["angle"] ));
		} ).ToArray();
		int movement = 0;
		var reference = rig.Bones.Select( b => clip.IsAdditive ? Transform.Zero : b.LocalTransform ).ToArray();
		var pose = new Transform[reference.Length];
		for ( int frame = 0; frame < count; ++frame )
		{
			reference.CopyTo( pose, 0 );
			foreach ( var block in blocks )
				if ( frame >= block.Start && frame <= block.End )
					foreach ( var segment in block.Segments ) segment.Read( frame - block.Start, frame, pose );
			if ( clip.IsAdditive )
				for ( int i = 0; i < pose.Length; ++i ) pose[i] = pose[i].WithScale( pose[i].Scale - Vector3.One );
			var motion = Transform.Zero;
			if ( movements.Length > 0 )
			{
				while ( movement + 1 < movements.Length && frame > movements[movement].End ) movement++;
				var from = movement == 0 ? default : movements[movement - 1];
				var to = movements[movement];
				float t = to.End == from.End ? 1 : Math.Clamp( (float)(frame - from.End) / (to.End - from.End), 0, 1 );
				motion = new Transform( Vector3.Lerp( from.Position, to.Position, t ), Rotation.FromYaw( from.Angle + (to.Angle - from.Angle) * t ) );
			}
			clip.AddFrame( pose, motion );
		}
		foreach ( var (name, samples) in morphs ) clip.AddMorphTrack( name, samples );
		foreach ( var entry in animation.Items( "m_eventArray" ).Cast<KV>() )
			AddEvent( clip, entry );
		return clip.Create( path );
	}

	static void AddEvent( ClipBuilder clip, KV entry )
	{
		var time = Math.Clamp( Convert.ToSingle( entry.GetValueOrDefault( "m_flCycle" ) ), 0, 1 );
		var duration = Math.Clamp( Convert.ToSingle( entry.GetValueOrDefault( "m_flDuration" ) ), 0, 1 - time );
		clip.AddEvent( time, new ClipEvent
		{
			Name = entry.GetValueOrDefault( "m_sEventName" ) as string,
			Options = entry.GetValueOrDefault( "m_sOptions" ) as string,
			Fields = entry.GetValueOrDefault( "m_EventData" ) as KV
		}, duration );
	}
}
