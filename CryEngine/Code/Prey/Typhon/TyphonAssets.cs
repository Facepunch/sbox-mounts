using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Prey.Archives;
using Prey.Formats;
using AnimClip = Sandbox.Animation.Clip;
using AnimGraph = Sandbox.Animation.Graph;
using AnimSkeleton = Sandbox.Animation.Skeleton;

namespace Prey;

/// <summary>What there is to know about an animation while it plays: how long it is and where it carries the alien.</summary>
internal sealed record ClipInfo( string Name, float Length, Transform[] Motion )
{
	/// <summary>Where the alien has got to, from where the animation began.</summary>
	public Transform MotionAt( float time )
	{
		float at = Math.Clamp( time / Length, 0, 1 ) * (Motion.Length - 1);
		int frame = Math.Min( (int)at, Motion.Length - 1 );
		return frame + 1 < Motion.Length ? Transform.Lerp( Motion[frame], Motion[frame + 1], at - frame, false ) : Motion[frame];
	}

	/// <summary>How far it goes in all, in units.</summary>
	public float Travel => Motion[^1].Position.Length;
}

/// <summary>A rig's animations, loaded for use in scenes.</summary>
internal sealed class RigAssets
{
	public Rig Rig { get; private set; }
	public AnimGraph Graph { get; private set; }

	/// <summary>By <see cref="Rig.Name"/>.</summary>
	public Dictionary<string, ClipInfo> Clips { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>What's heard during each animation: when, as a part of it, and the game's name for the sound. "step" is a footfall.</summary>
	public Dictionary<string, (float At, string Sound)[]> Heard { get; private set; } = new();

	public ClipInfo Clip( string clip ) => clip is not null && Clips.TryGetValue( Rig.Name( clip ), out var info ) ? info : null;

	/// <summary>How long a move takes, played as fast as it's meant to be.</summary>
	public float LengthOf( Move move ) => move.Clips.Sum( x => Clip( x )?.Length ?? 0 ) / move.Rate;

	public static async Task<RigAssets> Load( PreyGameMount host, Rig rig )
	{
		var assets = new RigAssets { Rig = rig };
		var clips = CreatureKind.ClipsOf( rig );
		var reading = clips.Chunk( 6 ).Select( part => GameTask.RunInThreadAsync( () => part.Select( x => host.PrepareClip( rig, x ) ).ToArray() ) ).ToArray();
		foreach ( var part in reading )
		{
			foreach ( var clip in await part )
			{
				if ( clip is not null )
					assets.Clips[clip.Name] = new ClipInfo( clip.Name, clip.Length, clip.Motion );
			}
		}

		assets.Heard = await GameTask.RunInThreadAsync( () => ReadHeard( host.Files, rig, clips ) );

		// From here on it has to be the main thread, so in small bites
		await GameTask.MainThread();
		await AnimSkeleton.LoadAsync( host.RigUri( rig, "skeleton.skel" ) );
		for ( int i = 0; i < clips.Length; i++ )
		{
			await AnimClip.LoadAsync( host.ClipUri( rig, clips[i] ) );
			if ( i % 4 == 3 )
				await GameTask.Yield();
		}
		await GameTask.MainThread();
		assets.Graph = await AnimGraph.LoadAsync( host.RigUri( rig, "moves.ag" ) );
		await GameTask.MainThread();
		return assets;
	}

	static Dictionary<string, (float, string)[]> ReadHeard( GameFiles files, Rig rig, string[] clips )
	{
		var heard = new Dictionary<string, (float, string)[]>( StringComparer.OrdinalIgnoreCase );
		try
		{
			if ( files.Read( $"{rig.Animations}{rig.Folder}.animevents" ) is not { } data )
				return heard;
			// They're listed by their whole paths
			var wanted = clips.ToDictionary( x => $"{rig.Animations}{x}.caf", Rig.Name, StringComparer.OrdinalIgnoreCase );
			foreach ( var animation in CryXml.Read( data ).Children )
			{
				if ( animation["name"] is not { } path || !wanted.TryGetValue( path.Replace( '\\', '/' ), out var name ) )
					continue;
				heard[name] = animation.Children.Select( x => (At: x.Number( "time", 0 ), Sound: "footstep".Equals( x["name"], StringComparison.OrdinalIgnoreCase ) ? "step" : x["parameter"]) )
					.Where( x => !string.IsNullOrEmpty( x.Sound ) && (x.Sound == "step" || x.Sound.StartsWith( "Play_", StringComparison.OrdinalIgnoreCase )) ).ToArray();
			}
		}
		catch ( Exception )
		{
			// It's quieter without them, and that's all
		}
		return heard;
	}
}

/// <summary>A kind of creature loaded for use in scenes, shared by all of that kind.</summary>
internal sealed class TyphonAssets
{
	public CreatureKind Kind { get; private set; }
	public RigAssets Rig { get; private set; }
	public Model Model { get; private set; }

	/// <summary>What there is to move in a person's face.</summary>
	public FaceBones Face { get; private set; }

	(string Group, int Choice)[] states;

	/// <summary>
	/// What to have a renderer show for each of these to be in a state, or in the last one before that which there is. The
	/// engine can't tell by itself which of the parts of a model made at runtime belong to a body group.
	/// </summary>
	public ulong? Showing( params (string Group, int Choice)[] wanted )
	{
		if ( states.Length == 0 )
			return null;
		ulong mask = 0;
		foreach ( var (group, choice) in wanted )
		{
			int at = Enumerable.Range( 0, states.Length ).Where( x => states[x].Group == group && states[x].Choice <= choice ).OrderBy( x => states[x].Choice ).LastOrDefault( -1 );
			if ( at >= 0 )
				mask |= 1ul << at;
		}
		return mask;
	}

	public static async Task<TyphonAssets> Load( PreyGameMount host, CreatureKind kind )
	{
		var rig = host.GetAssets( kind.Rig );
		var source = await GameTask.RunInThreadAsync( () => host.GetSource( kind ) );
		var materials = source.Materials.Concat( kind.LooseMaterials.Where( host.Files.Exists ).Select( x => new MaterialKey( x, 0 ) ) ).Distinct().ToArray();
		foreach ( var task in materials.Select( x => GameTask.RunInThreadAsync( () => host.PrepareMaterial( x ) ) ).ToArray() )
			await task;

		await GameTask.MainThread();
		foreach ( var material in materials )
		{
			await Material.LoadAsync( host.MaterialUri( material ) );
			await GameTask.Yield();
		}
		var model = await Model.LoadAsync( host.ModelUri( kind ) );
		var assets = new TyphonAssets { Kind = kind, Rig = await rig, Model = model, states = source.States, Face = kind.Rig.IsPerson ? new FaceBones( source ) : null };
		await GameTask.MainThread();
		// There are hundreds of them, and the graphics card has it now
		if ( kind.Rig.IsPerson )
			host.Forget( kind );
		return assets;
	}
}
