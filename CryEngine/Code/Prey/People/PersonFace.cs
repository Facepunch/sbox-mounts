using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Prey.Formats;
using Numerics = System.Numerics;

namespace Prey;

/// <summary>The bones that a face moves by, and how they rest.</summary>
internal sealed class FaceBones
{
	public string[] Names { get; }
	public uint[] Ids { get; }

	/// <summary>Relative to their parents.</summary>
	public Transform[] Rest { get; }

	public FaceBones( TyphonSource source )
	{
		int head = source.IndexOf( "head_jnt" );
		var face = new List<int>();
		for ( int i = 0; i < source.Names.Length; i++ )
		{
			int up = source.Parents[i];
			while ( up >= 0 && up != head )
				up = source.Parents[up];
			if ( up == head && head >= 0 )
				face.Add( i );
		}
		Names = face.Select( x => source.Names[x] ).ToArray();
		Ids = face.Select( x => source.Ids[x] ).ToArray();
		Rest = face.Select( x => source.Bind[source.Parents[x]].ToLocal( source.Bind[x] ) ).ToArray();
	}
}

/// <summary>Moves someone's face: they blink, look how they feel, and their lips go with what they say. Only from close by.</summary>
public sealed class PersonFace : Component
{
	const string Shared = "Animations/Characters/Humans/Shared_Animations/";

	/// <summary>From how far off there's any use in it.</summary>
	const float Near = 9 * Space.Metre;

	static readonly Dictionary<string, Task<ClipFile>> shared = new();

	Person person;
	SkinnedModelRenderer renderer;
	FaceBones bones;
	GameObject[] parts;
	ClipFile speech, blinking, look, before;
	string mood;
	float said, blink = 10, turned;
	bool dead, still;
	TimeUntil nextBlink;

	internal static void Add( Person person )
	{
		if ( !Application.IsHeadless && person.Assets?.Face is { Names.Length: > 0 } && person.GetComponent<PersonFace>( true ) is null )
			OwnPart.AddTo<PersonFace>( person.GameObject );
	}

	static Task<ClipFile> Common( string name )
	{
		if ( shared.TryGetValue( name, out var known ) && !known.IsFaulted )
			return known;
		return shared[name] = Read( $"{Shared}{name}.caf" );
	}

	static async Task<ClipFile> Read( string path )
	{
		if ( PreyGameMount.Current is not { } host )
			return null;
		return await GameTask.RunInThreadAsync( () =>
		{
			try
			{
				return host.Files.Read( path ) is { } data ? ClipFile.Read( data ) : null;
			}
			catch ( Exception )
			{
				return null;
			}
		} );
	}

	protected override void OnStart()
	{
		person = GetComponent<Person>();
		renderer = person?.Renderer;
		bones = person?.Assets?.Face;
		nextBlink = Game.Random.Float( 0.5f, 4 );
		_ = Prepare();
	}

	async Task Prepare() => blinking = await Common( "Blink/Blink" );

	/// <summary>Their lips go with that, if there's an animation of it.</summary>
	/// <param name="line">The sound's name, which has the voice and the line in it.</param>
	internal async void Speak( string line )
	{
		speech = null;
		if ( parts is null || line is null || !line.StartsWith( "Play_" ) || person?.Who is not { } who )
			return;
		var clip = await Read( $"Animations/Characters/Humans/Dialogue/{who.Voice:X}/{line}.caf" );
		if ( !IsValid )
			return;
		speech = clip;
		said = 0;
	}

	internal void Quiet() => speech = null;

	async void Feel( string how )
	{
		mood = how;
		var clip = how is null ? null : await Common( how );
		if ( !IsValid || mood != how )
			return;
		before = look;
		look = clip;
		turned = 0;
	}

	protected override void OnUpdate()
	{
		if ( bones is null || !renderer.IsValid() )
			return;
		dead |= !person.IsValid() || person.Health <= 0;
		if ( dead && still )
			return;
		bool near = renderer.WorldPosition.Distance( Sound.Listener.Position ) < Near;
		if ( parts is null )
		{
			if ( !near || dead )
				return;
			renderer.CreateBoneObjects = true;
			parts = bones.Names.Select( x => renderer.GetBoneObject( x ) ).ToArray();
			foreach ( var part in parts )
			{
				if ( part.IsValid() )
					part.Flags |= GameObjectFlags.ProceduralBone;
			}
		}
		if ( !near && !dead )
			return;

		float delta = Time.Delta;
		var feels = dead ? "EyesClosed/EyesClosed" : person.Feels;
		if ( feels != mood )
			Feel( feels );
		turned = MathF.Min( turned + delta * (dead ? 6 : 2.5f), 1 );
		still = dead && turned >= 1 && look is not null;
		if ( nextBlink && !dead )
		{
			blink = 0;
			nextBlink = Game.Random.Float( 2, 6 );
		}
		blink += delta;
		said += delta;
		if ( dead || speech is not null && said > speech.Length + 0.2f )
			speech = null;

		for ( int i = 0; i < parts.Length; i++ )
		{
			if ( !parts[i].IsValid() )
				continue;
			var at = bones.Rest[i];
			uint id = bones.Ids[i];
			if ( before is not null && turned < 1 )
				Put( ref at, before, id, 0, 1 - turned );
			if ( look is not null )
				// Their mouth is busy while they talk
				Put( ref at, look, id, 0, turned * (speech is null ? 1 : 0.6f) );
			if ( speech is not null )
				Put( ref at, speech, id, said * speech.FrameRate, 1 );
			if ( blinking is not null && blink < blinking.Length )
				Put( ref at, blinking, id, blink * blinking.FrameRate, 1 );
			parts[i].LocalTransform = at;
		}
	}

	static void Put( ref Transform at, ClipFile clip, uint bone, float frame, float part )
	{
		if ( !clip.Tracks.TryGetValue( bone, out var track ) )
			return;
		frame = clip.Start + MathF.Min( frame, clip.FrameCount - 1 );
		if ( track.Moves )
			at.Position += Space.Point( track.PositionAt( frame ) ) * part;
		if ( track.Turns )
			at.Rotation = (Rotation.Slerp( Rotation.Identity, Space.Turn( track.RotationAt( frame ) ), part ) * at.Rotation).Normal;
	}
}
