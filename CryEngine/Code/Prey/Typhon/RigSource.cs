using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Prey.Archives;
using Prey.Formats;
using Numerics = System.Numerics;

namespace Prey;

/// <summary>A rig's skeleton as read from the game, ready to be made into resources. Safe to use from any thread.</summary>
internal sealed class RigSource
{
	public Rig Rig { get; }

	/// <summary>A parent always comes before its children.</summary>
	public string[] Names { get; }
	readonly string[] known;
	public uint[] Ids { get; }
	public int[] Parents { get; }

	/// <summary>Where each bone rests: relative to its parent, and in the model.</summary>
	public Transform[] Local { get; }
	public Transform[] Bind { get; }

	/// <summary>Only for a tentacle: where its bones are in the game's model, which isn't how it stands here.</summary>
	public (Numerics.Vector3 Position, Numerics.Quaternion Rotation)[] Straight { get; }

	/// <summary>For each bone that hangs loose, how far along its strand it is, or -1.</summary>
	readonly int[] loose;

	public RigSource( GameFiles files, Rig rig )
	{
		Rig = rig;
		var character = CharacterFile.Read( files.Read, $"{rig.Characters}{rig.Character}.cdf" );
		var bones = SkeletonFile.Read( files.Read( character.Skeleton ) ).Bones;
		Names = bones.Select( x => x.Name ).ToArray();
		known = bones.Select( x => x.Name ).ToArray();
		Ids = bones.Select( x => x.Id ).ToArray();
		Parents = bones.Select( x => x.Parent ).ToArray();

		Bind = bones.Select( x => new Transform( Space.Point( x.Position ), Space.Turn( x.Rotation ) ) ).ToArray();
		if ( rig.Tentacle )
		{
			Straight = bones.Select( x => (x.Position, x.Rotation) ).ToArray();
			Bind = Bent( TentacleBend.Sway, 0 );
			// Whichever bone is last
			int tip = Array.IndexOf( Straight, Straight.MaxBy( x => x.Position.Y ) );
			Names[tip] = TentacleBend.Tip;
		}

		Local = Relative( Bind );
		loose = Names.Select( _ => -1 ).ToArray();
		for ( int i = 0; i < Names.Length; i++ )
		{
			if ( Parents[i] >= 0 && rig.Loose.Any( x => Names[i].Contains( x, StringComparison.OrdinalIgnoreCase ) ) )
				loose[i] = loose[Parents[i]] + 1;
		}
	}

	/// <summary>By the game's name for it.</summary>
	public int IndexOf( string bone ) => Array.FindIndex( known, x => x.Equals( bone, StringComparison.OrdinalIgnoreCase ) );

	Transform[] Relative( Transform[] pose )
	{
		var local = new Transform[pose.Length];
		for ( int i = 0; i < pose.Length; i++ )
			local[i] = Parents[i] < 0 ? pose[i] : pose[Parents[i]].ToLocal( pose[i] );
		return local;
	}

	/// <summary>How a tentacle's bones are at some moment of an animation, in the model.</summary>
	Transform[] Bent( string clip, float time )
	{
		var pose = new Transform[Straight.Length];
		for ( int i = 0; i < pose.Length; i++ )
		{
			var (position, rotation) = Straight[i];
			var (moved, turn) = TentacleBend.At( clip, time, position.Y );
			var aside = Numerics.Vector3.Transform( new Numerics.Vector3( position.X, 0, position.Z ), turn );
			pose[i] = new Transform( Space.Point( moved + aside ), Space.Turn( turn * rotation ) );
		}
		// The root stays where it is
		pose[0] = new Transform( Vector3.Zero, Rotation.Identity );
		return pose;
	}

	/// <summary>How a bone is turned in the model as an animation begins.</summary>
	public Rotation TurnedIn( GameFiles files, string clip, int bone )
	{
		if ( ReadClip( files, clip ) is not { } source )
			return Bind[bone].Rotation;
		var all = Rotation.Identity;
		for ( int i = bone; i >= 0; i = Parents[i] )
			all = source.Frames[0][i].Rotation * all;
		return all;
	}

	/// <summary>Reads one of its animations, or makes it.</summary>
	public ClipSource ReadClip( GameFiles files, string clip )
	{
		if ( Rig.Tentacle )
			return BendClip( clip );
		if ( Rig.Aims.FirstOrDefault( x => x.Clip == clip ) is { } aim )
			return AimClip( files, aim );

		// Some are but a part of a longer one: from which frame to which
		var (name, from, until) = (clip, 0, int.MaxValue);
		if ( clip.LastIndexOf( '@' ) is > 0 and var cut && clip[(cut + 1)..].Split( '_' ) is { Length: 2 } ends )
			(name, from, until) = (clip[..cut], int.Parse( ends[0] ), int.Parse( ends[1] ));
		if ( files.Read( Rig.FileOf( name ) ) is not { } data )
			return null;

		var file = ClipFile.Read( data );
		if ( Rig.Added.Contains( clip ) )
			return AddedClip( files, clip, file );
		from = Math.Clamp( from, 0, file.FrameCount - 1 );
		int count = Math.Min( file.FrameCount - 1, until ) - from + 1, start = file.Start + from;
		var tracks = Ids.Select( x => file.Tracks.GetValueOrDefault( x ) ).ToArray();
		var frames = new Transform[count][];
		for ( int f = 0; f < count; f++ )
		{
			var pose = frames[f] = Local.AsSpan().ToArray();
			float along = (float)f / Math.Max( count - 1, 1 );
			for ( int i = 0; i < pose.Length; i++ )
			{
				if ( tracks[i] is { } track )
				{
					pose[i] = new Transform(
						track.Moves ? Space.Point( track.PositionAt( start + f ) ) : Local[i].Position,
						track.Turns ? Space.Turn( track.RotationAt( start + f ) ) : Local[i].Rotation );
				}
				else if ( loose[i] >= 0 )
				{
					pose[i] = pose[i].WithRotation( (pose[i].Rotation * Swing( i, along, file.Length )).Normal );
				}
			}
		}

		if ( Rig.Staged is { } staged && name.StartsWith( staged.Path, StringComparison.Ordinal ) )
			return new ClipSource( Rig.Name( clip ), file.FrameRate, frames, TakeStaged( files, staged, file, frames, from ) );
		if ( WallHeight( name ) is { } wall )
			return new ClipSource( Rig.Name( clip ), file.FrameRate, frames, TakeWall( frames, TakeMotion( frames, Local[0], false ), wall, name ) );
		return new ClipSource( Rig.Name( clip ), file.FrameRate, frames, Rig.Carrier is null ? TakeMotion( frames, Local[0], clip.Contains( "_Mantle_" ) || clip.Contains( "_ClimbDown_" ) ) : TakeCarried( frames ) );
	}

	/// <summary>How far from a wall something is that clings to it, and how much lower than what the game has on the wall there.</summary>
	public const float OffWall = 0.35f * Space.Metre, UnderHold = 0.32f * Space.Metre;

	/// <summary>How high up a wall the game has a Mimic for one of its jumps there, or null when it isn't one.</summary>
	static float? WallHeight( string clip )
		=> !clip.Contains( "_JumpWall_" ) ? null : (clip.Contains( "_High" ) ? 2.99f : clip.Contains( "_Low" ) ? 1 : 1.95f) * Space.Metre;

	/// <summary>
	/// In the game's jumps to a wall and off it, the body goes up and down and what it belongs to stays on the floor. Here that goes
	/// along, and hangs in front of the wall while the body is on it.
	/// </summary>
	Transform[] TakeWall( Transform[][] frames, Transform[] motion, float high, string clip )
	{
		int cog = Math.Max( IndexOf( "cog_jnt" ), 0 );
		float High( int frame )
		{
			var at = frames[frame][cog];
			for ( int i = Parents[cog]; i >= 0; i = Parents[i] )
				at = frames[frame][i].ToWorld( at );
			return at.Position.z;
		}

		bool stays = clip.Contains( "_Idle" ), off = clip.Contains( "_Out_" );
		float rises = high - UnderHold, begins = High( 0 ), ends = High( frames.Length - 1 ), most = 0;
		var there = new Vector3( OffWall, 0, UnderHold );
		var made = new Transform[frames.Length];
		for ( int f = 0; f < frames.Length; f++ )
		{
			// How much of the way it has done, as its body has
			float now = High( f );
			float part = off ? (begins - now) / (begins - (0.6f * Space.Metre - high)) : (now - 0.45f * Space.Metre) / (ends - 0.45f * Space.Metre);
			most = stays ? 0 : f == frames.Length - 1 ? 1 : Math.Clamp( part, most, 1 );
			var moved = off ? new Vector3( OffWall * most, 0, -rises * most ) : new Vector3( -OffWall * most, 0, rises * most );
			made[f] = new Transform( motion[f].Position + moved, motion[f].Rotation );
			frames[f][0].Position += (off || stays ? there : Vector3.Zero) - moved;
		}
		return made;
	}

	Transform[] stands;

	/// <summary>Every bone as the first of its moods begins, or as it rests when it has none.</summary>
	Transform[] Stands( GameFiles files )
		=> stands ??= Rig.AddedTo is { } own && ReadClip( files, own ) is { } from ? from.Frames[0] : Rig.Moods.Length > 0 && ReadClip( files, Rig.Moods[0] ) is { } idle ? idle.Frames[0] : Local;

	/// <summary>An animation of what's added to how it stands.</summary>
	ClipSource AddedClip( GameFiles files, string clip, ClipFile file )
	{
		var stands = Stands( files );
		var tracks = Ids.Select( x => file.Tracks.GetValueOrDefault( x ) ).ToArray();
		var frames = new Transform[file.FrameCount][];
		for ( int f = 0; f < frames.Length; f++ )
		{
			var pose = frames[f] = stands.AsSpan().ToArray();
			for ( int i = 0; i < pose.Length; i++ )
			{
				if ( tracks[i] is not { } track )
					continue;
				if ( track.Moves )
					pose[i].Position += Space.Point( track.PositionAt( file.Start + f ) );
				if ( track.Turns )
					pose[i].Rotation = (Space.Turn( track.RotationAt( file.Start + f ) ) * pose[i].Rotation).Normal;
			}
		}
		return new ClipSource( Rig.Name( clip ), file.FrameRate, frames, Enumerable.Repeat( new Transform( Vector3.Zero, Rotation.Identity ), frames.Length ).ToArray() );
	}

	/// <summary>
	/// A robot that's knocked aside has its whole body go, and not its root. That's taken off the animation too, unless it
	/// comes back to where it was.
	/// </summary>
	Transform[] TakeCarried( Transform[][] frames )
	{
		int carrier = Math.Max( IndexOf( Rig.Carrier ), 0 );
		var above = new Transform( Vector3.Zero, Rotation.Identity );
		for ( int i = Parents[carrier]; i >= 0; i = Parents[i] )
			above = Local[i].ToWorld( above );
		var motion = frames.Select( x => new Transform( (above.PointToWorld( x[carrier].Position ) - above.PointToWorld( frames[0][carrier].Position )).WithZ( 0 ), Rotation.Identity ) ).ToArray();
		if ( motion[^1].Position.Length < 0.25f * Space.Metre )
			return Enumerable.Repeat( new Transform( Vector3.Zero, Rotation.Identity ), frames.Length ).ToArray();
		for ( int f = 0; f < frames.Length; f++ )
			frames[f][carrier].Position = above.PointToLocal( above.PointToWorld( frames[f][carrier].Position ) - motion[f].Position );
		return motion;
	}

	/// <summary>
	/// Has it begin where it stands rather than where the scene has it, and go from there. Wherever in the scene the animation
	/// begins, it's counted from the same place, so that all who are together in the scene are together here.
	/// </summary>
	Transform[] TakeStaged( GameFiles files, Staging staged, ClipFile file, Transform[][] frames, int from )
	{
		int bone = Math.Max( IndexOf( staged.Bone ), 0 );
		var track = file.Tracks.GetValueOrDefault( Ids[bone] );
		// What's above that bone doesn't move in these
		var above = new Transform( Vector3.Zero, Rotation.Identity );
		for ( int i = Parents[bone]; i >= 0; i = Parents[i] )
			above = frames[0][i].ToWorld( above );
		Transform At( int frame )
		{
			frame = file.Start + Math.Clamp( frame, 0, file.FrameCount - 1 );
			return above.ToWorld( new Transform( track is { Moves: true } ? Space.Point( track.PositionAt( frame ) ) : Local[bone].Position, track is { Turns: true } ? Space.Turn( track.RotationAt( frame ) ) : Local[bone].Rotation ) );
		}

		var stands = (ReadClip( files, Rig.Idle )?.Frames[0] ?? Local)[bone].Rotation;
		float Heading( int frame ) => (At( frame ).Rotation * stands.Inverse).Yaw();
		float first = Heading( staged.Upright ), turned = (Heading( staged.Until ) - first) % 360;
		turned = turned > 180 ? turned - 360 : turned < -180 ? turned + 360 : turned;
		var straight = Rotation.FromYaw( -first );
		var begins = At( staged.From ).Position.WithZ( 0 );
		Transform Went( int frame )
		{
			float along = Math.Clamp( (float)(frame - staged.Turns) / (staged.Until - staged.Turns), 0, 1 );
			return new Transform( straight * (At( frame ).Position.WithZ( 0 ) - begins), Rotation.FromYaw( turned * along * along * (3 - 2 * along) ) );
		}

		var start = Went( from );
		var motion = new Transform[frames.Length];
		for ( int f = 0; f < frames.Length; f++ )
		{
			var went = Went( from + f );
			motion[f] = start.ToLocal( went );
			var pose = frames[f];
			var root = pose[0];
			for ( int i = 1; i < pose.Length; i++ )
			{
				if ( Parents[i] != 0 )
					continue;
				var there = root.ToWorld( pose[i] );
				pose[i] = Local[0].ToLocal( went.ToLocal( new Transform( straight * (there.Position - begins), (straight * there.Rotation).Normal ) ) );
			}
			pose[0] = Local[0];
		}
		return motion;
	}

	/// <summary>A strand that hangs loose drifts to and fro, more toward its end, and comes round with the animation.</summary>
	Rotation Swing( int bone, float along, float length )
	{
		int first = bone;
		while ( loose[first] > 0 )
			first = Parents[first];
		float turns = MathF.Max( MathF.Round( length / 3.2f ), 1 );
		float angle = MathF.Tau * (along * turns + first * 0.37f - loose[bone] * 0.13f);
		float far = 2.5f + Math.Min( loose[bone], 5 ) * 0.9f;
		return Rotation.FromAxis( Vector3.Left, MathF.Sin( angle ) * far ) * Rotation.FromAxis( Vector3.Up, MathF.Sin( angle + 1.4f + first ) * far * 0.8f );
	}

	/// <summary>One bone turning from one end to the other, and all else as it stands.</summary>
	ClipSource AimClip( GameFiles files, Aim aim )
	{
		const int count = 61;
		var local = Stands( files );
		var bind = new Transform[local.Length];
		for ( int i = 0; i < bind.Length; i++ )
			bind[i] = Parents[i] < 0 ? local[i] : bind[Parents[i]].ToWorld( local[i] );
		int bone = Math.Max( IndexOf( aim.Bone ), 0 ), parent = Parents[bone];
		var frames = new Transform[count][];
		for ( int f = 0; f < count; f++ )
		{
			float angle = MathX.Lerp( aim.Least, aim.Most, f / (count - 1f) );
			// Left and up are the model's, whichever way the bone lies
			var turned = Rotation.FromAxis( aim.Up ? Vector3.Up : Vector3.Left, angle ) * bind[bone].Rotation;
			frames[f] = local.AsSpan().ToArray();
			frames[f][bone] = local[bone].WithRotation( (parent < 0 ? turned : bind[parent].Rotation.Inverse * turned).Normal );
		}
		return new ClipSource( aim.Clip, 30, frames, Enumerable.Repeat( new Transform( Vector3.Zero, Rotation.Identity ), count ).ToArray() );
	}

	ClipSource BendClip( string clip )
	{
		const float rate = 30;
		float length = clip == TentacleBend.Slam ? TentacleBend.SlamLength : TentacleBend.SwayLength;
		int count = (int)(length * rate) + 1;
		var frames = new Transform[count][];
		for ( int f = 0; f < count; f++ )
			frames[f] = Relative( Bent( clip, f / rate ) );
		return new ClipSource( clip, rate, frames, Enumerable.Repeat( new Transform( Vector3.Zero, Rotation.Identity ), count ).ToArray() );
	}

	/// <summary>
	/// The root carries an alien along the ground and turns it, and the body moves over that. It's taken off the
	/// animation, to move the alien itself by.
	/// </summary>
	/// <param name="rises">It goes up or down as well.</param>
	static Transform[] TakeMotion( Transform[][] frames, Transform rest, bool rises )
	{
		static float Heading( Rotation rotation, Rotation rest ) => (rotation * rest.Inverse).Yaw();

		var motion = new Transform[frames.Length];
		var first = frames[0][0];
		float start = Heading( first.Rotation, rest.Rotation );
		var toStart = Rotation.FromYaw( -start );
		for ( int f = 0; f < frames.Length; f++ )
		{
			var root = frames[f][0];
			float yaw = Heading( root.Rotation, rest.Rotation );
			motion[f] = new Transform( toStart * (root.Position - first.Position).WithZ( rises ? root.Position.z - first.Position.z : 0 ), Rotation.FromYaw( yaw - start ) );
			frames[f][0] = new Transform( rest.Position.WithZ( rises ? first.Position.z : root.Position.z ), (Rotation.FromYaw( -yaw ) * root.Rotation).Normal );
		}
		return motion;
	}
}

/// <summary>An animation as it's played: every bone in every frame, relative to its parent, and how it carries the alien along.</summary>
internal sealed record ClipSource( string Name, float Rate, Transform[][] Frames, Transform[] Motion )
{
	public float Length => Math.Max( Frames.Length - 1, 1 ) / Rate;
}
