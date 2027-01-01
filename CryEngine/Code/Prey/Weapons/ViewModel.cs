using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Mounting;
using AnimClip = Sandbox.Animation.Clip;
using AnimGraph = Sandbox.Animation.Graph;
using AnimSkeleton = Sandbox.Animation.Skeleton;
using GB = Sandbox.Animation.GraphBuilder;
using SMB = Sandbox.Animation.GraphBuilder.StateMachineBuilder;

namespace Prey;

/// <summary>The arms with a weapon in them.</summary>
internal sealed class ViewModelLoader( WeaponKind kind ) : ResourceLoader<PreyGameMount>
{
	protected override object Load()
	{
		var source = Host.GetSource( kind );
		var builder = Model.Builder.WithName( Path );
		for ( int i = 0; i < source.Names.Length; i++ )
			builder.AddBone( source.Names[i], source.Bind[i].Position, source.Bind[i].Rotation, source.Parents[i] < 0 ? null : source.Names[source.Parents[i]] );
		foreach ( var part in source.Parts )
		{
			var mesh = new Mesh( Material.Load( Host.MaterialUri( part.Material ) ), MeshPrimitiveType.Triangles );
			mesh.CreateVertexBuffer( part.Vertices.Length, part.Vertices.AsSpan() );
			mesh.CreateIndexBuffer( part.Indices.Length, part.Indices.AsSpan() );
			mesh.Bounds = part.Bounds;
			builder.AddMesh( mesh );
		}
		// They're always right before one's eyes
		return builder.WithViewBounds( BBox.FromPositionAndSize( source.Eye, 5 * Space.Metre ) ).Create();
	}
}

/// <summary>A weapon as it lies around, or is in the hand of someone else.</summary>
internal sealed class WeaponModelLoader( WeaponKind kind ) : ResourceLoader<PreyGameMount>
{
	protected override async Task<object> LoadAsync()
	{
		var host = Host;
		if ( ThreadSafe.IsMainThread )
			return Create( ViewSource.ReadAlone( host.Files, kind ) );
		var parts = ViewSource.ReadAlone( host.Files, kind );
		foreach ( var task in parts.Select( x => x.Material ).Distinct().Select( x => GameTask.RunInThreadAsync( () => host.PrepareMaterial( x ) ) ).ToArray() )
			await task;
		await GameTask.MainThread();
		return Create( parts );
	}

	object Create( ModelPart[] parts )
	{
		var builder = Model.Builder.WithName( Path );
		var bounds = parts[0].Bounds;
		foreach ( var part in parts )
		{
			var vertices = part.Vertices.Select( x => new ViewSource.Plain { Position = x.Position, Normal = x.Normal, Tangent = x.Tangent, TexCoord0 = x.TexCoord0, TexCoord1 = x.TexCoord1, Color = x.Color } ).ToArray();
			var mesh = new Mesh( Material.Load( Host.MaterialUri( part.Material ) ), MeshPrimitiveType.Triangles );
			mesh.CreateVertexBuffer( vertices.Length, vertices.AsSpan() );
			mesh.CreateIndexBuffer( part.Indices.Length, part.Indices.AsSpan() );
			mesh.Bounds = part.Bounds;
			builder.AddMesh( mesh );
			bounds = bounds.AddBBox( part.Bounds );
		}
		builder.AddCollisionBox( bounds.Size / 2, bounds.Center, Rotation.Identity );
		return builder.WithMass( kind.Mass ).WithSurface( "metal" ).Create();
	}
}

/// <summary>The skeleton of a pair of arms with a weapon.</summary>
internal sealed class ViewSkeleton( WeaponKind kind ) : ResourceLoader<PreyGameMount>
{
	protected override object Load()
	{
		var source = Host.GetSource( kind );
		var builder = AnimSkeleton.Builder;
		for ( int i = 0; i < source.Names.Length; i++ )
			builder.AddBone( source.Names[i], source.Local[i], source.Parents[i] < 0 ? null : source.Names[source.Parents[i]] );
		return builder.Create( Path );
	}
}

/// <summary>Something they do.</summary>
internal sealed class ViewClip( WeaponKind kind, string clip ) : ResourceLoader<PreyGameMount>
{
	protected override object Load()
	{
		var source = Host.GetClip( kind, clip );
		var builder = AnimClip.Builder;
		builder.Skeleton = AnimSkeleton.Load( Host.ArmsUri( kind, "skeleton.skel" ) );
		builder.FrameRate = source.Rate;
		for ( int f = 0; f < source.Frames.Length; f++ )
			builder.AddFrame( source.Frames[f], source.Motion[f] );
		return builder.Create( Path );
	}
}

/// <summary>How all of that is put together: a way to go along, and over it one thing at a time that they do.</summary>
internal sealed class ViewGraph( WeaponKind kind ) : ResourceLoader<PreyGameMount>
{
	/// <summary>They take turns, so that one can blend into the next.</summary>
	public const int Slots = 3;

	protected override object Load()
	{
		var clips = ViewSource.ClipsOf( kind ).ToDictionary( x => x, x => AnimClip.Load( Host.ArmsUri( kind, $"{x}.anim" ) ) );
		var gb = new GB().WithSkeleton( AnimSkeleton.Load( Host.ArmsUri( kind, "skeleton.skel" ) ) );
		var settings = new GB.TimeControlledClipSettings { SampleRootMotion = false };

		// The builder wants every parameter before the first node
		var (idle, stride) = (gb.FloatParameter( "idle", 0, 1 ), gb.FloatParameter( "stride", 0, 1 ));
		var ways = new[] { ViewSource.Walk, ViewSource.Run, ViewSource.Sprint }.Where( clips.ContainsKey ).Select( x => (Name: x, Weight: gb.FloatParameter( x, 0, 1 )) ).ToArray();
		var (slot, blend) = (gb.FloatParameter( "slot", 0, Slots ), gb.FloatParameter( "blend", 0, 1 ));
		var times = Enumerable.Range( 1, Slots ).Select( x => gb.FloatParameter( $"time{x}", 0, 1 ) ).ToArray();
		var choices = Enumerable.Range( 1, Slots ).Select( x => gb.IdParameter( $"clip{x}" ) ).ToArray();

		GB.Node pose = gb.TimeControlledClip( clips[ViewSource.Idle], idle, settings );
		foreach ( var (name, weight) in ways )
			pose = gb.Blend( pose, gb.TimeControlledClip( clips[name], stride, settings ), weight );

		var machine = gb.StateMachine();
		var states = new List<SMB.State> { machine.AddState( pose ) };
		for ( int i = 0; i < Slots; i++ )
		{
			var options = kind.Moves.Where( x => clips[x.Name].IsValid() ).Select( x => (x.Name, gb.TimeControlledClip( clips[x.Name], times[i], settings )) ).ToArray();
			states.Add( machine.AddState( gb.IdBasedSelector( choices[i], options ) ) );
		}
		for ( int to = 0; to < states.Count; to++ )
		{
			for ( int from = 0; from < states.Count; from++ )
			{
				if ( from == to )
					continue;
				var transition = machine.CreateTransition( states[to], new GB.TransitionSettings { Duration = 0.1f, DurationOverride = blend, CanBeForced = true } );
				machine.AddTransition( states[from], states[to], transition, new SMB.TransitionRouteSettings { Condition = gb.Compare( slot, GB.FloatComparison.NearEqual, to, 0.25f ), CanBeForced = true } );
			}
		}
		machine.SetDefaultState( states[0] );
		return gb.Create( machine.Build(), Path );
	}
}

/// <summary>A weapon's arms, loaded for use.</summary>
internal sealed class ViewAssets
{
	public WeaponKind Kind { get; private set; }
	public Model Model { get; private set; }
	public AnimGraph Graph { get; private set; }
	public Vector3 Eye { get; private set; }
	public (string Bone, Transform At) Muzzle { get; private set; }

	/// <summary>How long each of the things they do takes.</summary>
	public Dictionary<string, float> Lengths { get; } = new();

	public static async Task<ViewAssets> Load( PreyGameMount host, WeaponKind kind )
	{
		var clips = ViewSource.ClipsOf( kind );
		if ( kind.InOwnHands )
		{
			await GameTask.MainThread();
			await OwnHands.Load();
		}
		var source = await GameTask.RunInThreadAsync( () => host.GetSource( kind ) );
		var assets = new ViewAssets { Kind = kind, Eye = source.Eye, Muzzle = source.Muzzle };
		var reading = clips.Chunk( 5 ).Select( part => GameTask.RunInThreadAsync( () => part.Select( x => host.PrepareClip( kind, x ) ).ToArray() ) ).ToArray();
		var painting = source.Materials.Select( x => GameTask.RunInThreadAsync( () => host.PrepareMaterial( x ) ) ).ToArray();
		foreach ( var part in reading )
		{
			foreach ( var clip in await part )
				assets.Lengths[clip.Name] = clip.Length;
		}
		foreach ( var task in painting )
			await task;

		// From here on it has to be the main thread, so in small bites
		await GameTask.MainThread();
		foreach ( var material in source.Materials )
		{
			await Material.LoadAsync( host.MaterialUri( material ) );
			await GameTask.Yield();
		}
		await AnimSkeleton.LoadAsync( host.ArmsUri( kind, "skeleton.skel" ) );
		for ( int i = 0; i < clips.Length; i++ )
		{
			await AnimClip.LoadAsync( host.ArmsUri( kind, $"{clips[i]}.anim" ) );
			if ( i % 4 == 3 )
				await GameTask.Yield();
		}
		await GameTask.MainThread();
		assets.Graph = await AnimGraph.LoadAsync( host.ArmsUri( kind, "moves.ag" ) );
		assets.Model = await Model.LoadAsync( host.ArmsUri( kind, "arms.vmdl" ) );
		await GameTask.MainThread();
		return assets;
	}
}

/// <summary>Has a pair of arms do what's done with the weapon in them.</summary>
internal sealed class ViewAnimator( ViewAssets assets, SkinnedModelRenderer renderer )
{
	int slot;
	string move;
	float age, length, rate = 1, idle, stride, walk, run, sprint;
	bool holds, loops;
	readonly Queue<(string Name, bool Loop)> then = new();

	public string Move => move;

	/// <param name="rate">How much faster than the game has it.</param>
	/// <param name="hold">It stays at the end, until there's something else.</param>
	/// <param name="loop">It goes round, until there's something else.</param>
	public void Play( string name, float blend = 0.08f, float rate = 1, bool hold = false, bool loop = false )
	{
		then.Clear();
		Begin( name, blend );
		(this.rate, holds, loops) = (rate, hold, loop);
	}

	/// <summary>Has something follow.</summary>
	public void Then( string name, bool loop = false )
	{
		if ( move is null )
			Play( name, loop: loop );
		else
			then.Enqueue( (name, loop) );
	}

	void Begin( string name, float blend )
	{
		var parameters = renderer.Animation.Parameters;
		parameters.TrySet( "blend", blend );
		(move, age, rate, holds, loops) = (name, 0, 1, false, false);
		if ( name is null || !assets.Lengths.TryGetValue( name, out length ) )
		{
			move = null;
			parameters.TrySet( "slot", 0f );
			return;
		}
		slot = slot % ViewGraph.Slots + 1;
		parameters.TrySet( $"clip{slot}", name );
		parameters.TrySet( $"time{slot}", 0f );
		parameters.TrySet( "slot", (float)slot );
	}

	public void End( float blend = 0.2f )
	{
		then.Clear();
		Begin( null, blend );
	}

	/// <param name="speed">How fast they go, in metres a second.</param>
	public void Update( float delta, float speed, bool grounded )
	{
		var parameters = renderer.Animation.Parameters;
		float Near( float from, float to, float by ) => from < to ? MathF.Min( from + by, to ) : MathF.Max( from - by, to );
		bool walks = assets.Lengths.ContainsKey( ViewSource.Walk );
		float fast = grounded ? speed : 0;
		walk = Near( walk, walks ? Math.Clamp( fast / 1.5f, 0, 1 ) : 0, delta * 5 );
		// Those without a walk of their own do as they run, only less
		run = Near( run, walks ? Math.Clamp( (fast - 2.4f) / 1.6f, 0, 1 ) : Math.Clamp( fast / 4, 0, 1 ), delta * 5 );
		sprint = Near( sprint, move is null ? Math.Clamp( (fast - 5.6f) / 1.2f, 0, 1 ) : 0, delta * (move is null ? 4 : 10) );
		parameters.TrySet( ViewSource.Walk, walk );
		parameters.TrySet( ViewSource.Run, run );
		parameters.TrySet( ViewSource.Sprint, sprint );
		idle = Wrap( idle + delta / Length( ViewSource.Idle, 8 ) );
		stride = Wrap( stride + delta / MathX.Lerp( MathX.Lerp( Length( walks ? ViewSource.Walk : ViewSource.Run, 1 ) * 1.1f, Length( ViewSource.Run, 1 ), run ), Length( ViewSource.Sprint, 0.7f ), sprint ) );
		parameters.TrySet( "idle", idle );
		parameters.TrySet( "stride", stride );

		if ( move is null )
			return;
		age += delta * rate;
		if ( age >= length )
		{
			if ( then.TryDequeue( out var next ) )
			{
				Begin( next.Name, 0.06f );
				loops = next.Loop;
				return;
			}
			if ( loops )
				age %= MathF.Max( length, 0.01f );
			else if ( !holds )
			{
				End();
				return;
			}
		}
		parameters.TrySet( $"time{slot}", Math.Clamp( age / MathF.Max( length, 0.01f ), 0, 1 ) );
	}

	float Length( string name, float otherwise ) => MathF.Max( assets.Lengths.GetValueOrDefault( name, otherwise ), 0.1f );
	static float Wrap( float x ) => x - MathF.Floor( x );
}
