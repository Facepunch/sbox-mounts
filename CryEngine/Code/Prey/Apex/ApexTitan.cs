using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Mounting;
using Prey.Audio;
using Prey.Formats;
using Prey.Maps;
using Prey.Textures;

namespace Prey.Apex;

/// <summary>What every Apex is made of. Made once.</summary>
internal sealed class ApexParts
{
	[StructLayout( LayoutKind.Sequential )]
	internal struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 TexCoord;
		[VertexLayout.TexCoord] public Vector2 Light;

		/// <summary>How far it's carried about, how many metres one of its units is, and how far it ripples, both in metres.</summary>
		[VertexLayout.Color] public Vector4 Flow;
	}

	/// <summary>How far all of it is carried about while it stays where it is, and how far its hide ripples. The game's own goes in waves like that, too.</summary>
	const float Carried = 6.5f, Ripples = 2.4f;

	readonly PreyGameMount host;
	readonly Lazy<List<ApexShape.Part>> head;
	readonly Lazy<Pixels> light, eye, glow, haze, sky, burst;
	readonly Lazy<(ApexHide.Limbs Limbs, ShapeRecording Recording)> recorded;
	readonly Lazy<ApexBody> body;

	/// <summary>What there is of its gold and of its eyes, in all sizes, and the light that goes over them.</summary>
	readonly Lazy<(List<Pixels> Shape, List<Pixels> Light)?> nerves, eyes;

	/// <summary>What there is of all that it's made of, in all sizes: the cloth of strands of each of its materials, the same without holes, and the gold on it.</summary>
	sealed record Cloth( List<Pixels>[] Cut, Vector2[] Crawls, List<Pixels> Filled, List<Pixels> Web, List<Pixels> Threads );
	readonly Lazy<Cloth> cloth;
	readonly Dictionary<int, Material> cut = new();
	Material strandMaterial, threadMaterial, eyeMaterial, hideMaterial, nerveMaterial;
	Texture lightTexture;
	Model glowModel, hazeModel, holeModel, burstModel;
	Material holeMaterial, burstMaterial;

	public ApexParts( PreyGameMount host )
	{
		this.host = host;
		head = new( () => ApexShape.ReadHead( path => host.Files.Read( path ) ) );
		light = new( ApexShape.Light );
		eye = new( ApexShape.Eye );
		glow = new( ApexShape.Glow );
		haze = new( ApexShape.Haze );
		burst = new( ApexShape.Burst );
		sky = new( () => ApexArrival.Sky( path => host.Files.Read( path ) ) );
		recorded = new( ReadRecording );
		cloth = new( ReadCloth );
		body = new( () => ApexBody.Read( path => host.Files.Read( path ) ) );
		nerves = new( () => ApexBody.Gold( path => host.Files.Read( path ) ) is { } its ? (SkyParts.Smaller( its.Shape ), SkyParts.Smaller( its.Light )) : null );
		eyes = new( () => ApexBody.Eyes( path => host.Files.Read( path ) ) is { } its ? (ApexShape.Sizes( its.Shape ), SkyParts.Smaller( its.Light )) : null );
	}

	/// <summary>All of it has the materials of the game's own body: its head, whatever grows out of it, and the one that swims here first.</summary>
	Cloth ReadCloth()
	{
		if ( host.Files.Read( ApexBody.Materials ) is not { } data )
			return null;
		var materials = MaterialFile.Read( data, ApexBody.Materials ).Take( ApexBody.GoldMaterial ).ToArray();
		var all = materials.Select( x => x.Maps.TryGetValue( "Diffuse", out var map ) ? ApexHide.Strands( host.Files.Read, map.Path, x.AlphaTest ) : null ).ToArray();
		if ( all.Length < ApexBody.GoldMaterial || all.Any( x => x is null ) )
			return null;
		var (web, threads) = nerves.Value is { } its ? (SkyParts.Smaller( ApexHide.Web( all[0], its.Shape[0] ) ), SkyParts.Smaller( ApexBody.Threads( its.Shape[0], its.Light[0] ) )) : default;
		return new( all.Select( ApexShape.Sizes ).ToArray(), materials.Select( x => new Vector2( x.Maps["Diffuse"].MoveU, x.Maps["Diffuse"].MoveV ) ).ToArray(), SkyParts.Smaller( ApexShape.Filled( all[0] ) ), web, threads );
	}

	(ApexHide.Limbs, ShapeRecording) ReadRecording()
	{
		try
		{
			if ( host.Files.OpenApart( ApexArrival.Archive )( ApexArrival.File ) is not { } data || ShapeRecording.Read( data ) is not { } recording )
				return default;
			return (ApexHide.Read( recording ), recording);
		}
		catch ( Exception e )
		{
			// It can come up without that, too
			Log.Warning( $"Prey: the Apex's arrival can't be read: {e.Message}" );
			return default;
		}
	}

	/// <summary>How one of them comes, or null if the game doesn't have that. Slow the first time, and for any thread.</summary>
	public ApexArrival ArrivalOf( int seed ) => cloth.Value is not null && recorded.Value is { Limbs: { } limbs, Recording: { } recording } ? new( recording, limbs, seed ) : null;

	/// <summary>What its body is made of, or null if that isn't there. The same goes for it.</summary>
	public ApexHide.Limbs Limbs => cloth.Value is null ? null : recorded.Value.Limbs;
	/// <summary>The game's own body, or null if that isn't there, or what it's cut out of isn't. The same goes for it.</summary>
	public ApexBody Body => Limbs is not null && nerves.Value is not null ? body.Value : null;
	public bool PrepareHole() => sky.Value is not null && burst.Value is not null;

	/// <summary>Whether the game has its head.</summary>
	public static bool IsThere( PreyGameMount host ) => host.Files.Exists( ApexShape.HeadFile );

	/// <summary>Reads and paints everything ahead. Any thread.</summary>
	public bool Prepare()
	{
		if ( cloth.Value is not null )
			_ = (recorded.Value, Body);
		_ = eyes.Value;
		return head.Value is not null && cloth.Value is not null && light.Value is not null && eye.Value is not null && glow.Value is not null && haze.Value is not null;
	}

	/// <summary>Main thread only, as is all that follows.</summary>
	Material EyeLight
	{
		get
		{
			if ( eyeMaterial.IsValid() )
				return eyeMaterial;
			if ( eyes.Value is not { } its )
				return eyeMaterial = SkyParts.Glowing( "apex_eyes", eye.Value, 1.2f, twoSided: true );
			eyeMaterial = SkyParts.SelfLit( "apex_eyes", SkyParts.Upload( "apex_eye_shapes", its.Shape ), SkyParts.Upload( "apex_eye_light", its.Light ), 1.4f, twoSided: true );
			eyeMaterial.SetFeature( "F_ALPHA_TEST", 1 );
			eyeMaterial.Set( "g_flAlphaTestReference", 0.5f );
			eyeMaterial.Set( "g_vSelfIllumScrollSpeed", new Vector2( 0.012f, 0.03f ) );
			return eyeMaterial;
		}
	}

	/// <summary>The gold of the game's own body. Light goes over it by the second set of coordinates.</summary>
	Material Nerves
	{
		get
		{
			if ( nerveMaterial.IsValid() || nerves.Value is not { } its )
				return nerveMaterial;
			nerveMaterial = Flowing( "apex_nerves", SkyParts.Upload( "apex_nerve_shapes", its.Shape ), Defaults.White );
			nerveMaterial.SetFeature( "F_TRANSLUCENT", 1 );
			nerveMaterial.Set( "g_tFire", Fire );
			nerveMaterial.Set( "g_vFireGoes", FireGoes );
			nerveMaterial.Set( "g_flBright", MathF.Pow( 2, NervesBright ) );
			return nerveMaterial;
		}
	}
	const float NervesBright = 1.8f;
	static Vector2 FireGoes => new( ApexBody.FireGoes, ApexBody.FireGoes * 0.6f );

	/// <summary>What one of its arms is made of, or a part of its body, and whether it's nothing but light.</summary>
	public (Material Its, bool Light) Of( ApexShape.Arm arm ) => arm switch
	{
		{ Material: ApexBody.GoldMaterial } => (Nerves, true),
		{ Material: >= 0 } => (Cut( arm.Material ), false),
		{ Hide: true } => (Hide, false),
		_ => (Strands, false)
	};

	/// <summary>One of its body's materials: strands cut out of a cloth, and the light on them in the second set of coordinates. They flow along it.</summary>
	Material Cut( int which )
	{
		if ( cut.TryGetValue( which, out var made ) && made.IsValid() )
			return made;
		return cut[which] = Wet( $"apex_cloth_{which}", cloth.Value.Cut[which], which );
	}

	/// <summary>What its arms are covered with, which is what most of its body is, and the same gold as on that.</summary>
	public Material Hide
	{
		get
		{
			if ( hideMaterial.IsValid() )
				return hideMaterial;
			hideMaterial = Wet( "apex_hide", cloth.Value.Cut[0], 0 );
			if ( cloth.Value.Web is not { } web )
				return hideMaterial;
			hideMaterial.Set( "g_tWeb", SkyParts.Upload( "apex_web_shape", web ) );
			hideMaterial.Set( "g_tFire", Fire );
			hideMaterial.Set( "g_vFireGoes", FireGoes );
			hideMaterial.Set( "g_flGold", MathF.Pow( 2, WebBright ) );
			return hideMaterial;
		}
	}

	/// <summary>The same for single strands, which are too thin to have holes.</summary>
	Material Strands
	{
		get
		{
			if ( strandMaterial.IsValid() )
				return strandMaterial;
			strandMaterial = Wet( "apex_strands", cloth.Value.Filled, 0 );
			strandMaterial.Set( "g_flHoles", 0f );
			return strandMaterial;
		}
	}

	Material Wet( string name, List<Pixels> sizes, int crawls )
	{
		if ( !lightTexture.IsValid() )
			lightTexture = SkyParts.Upload( "apex_light", SkyParts.Smaller( light.Value ) );
		// The light on it is multiplied by how round its strands are
		var material = Flowing( name, SkyParts.Upload( name, sizes ), lightTexture );
		material.Set( "g_vCrawls", cloth.Value.Crawls[crawls] );
		return material;
	}

	/// <summary>Something that goes in waves along with all the rest of it, and flows if it isn't told not to.</summary>
	/// <param name="shade">What falls on it, by the second set of coordinates.</param>
	static Material Flowing( string name, Texture strands, Texture shade )
	{
		var material = Material.Create( $"mount://{PreyGameMount.Id}/apex/{name}.vmat", "shaders/prey_apex.shader" );
		material.Set( "g_tStrands", strands );
		material.Set( "g_tShade", shade );
		material.Set( "g_tWeb", Defaults.Black );
		material.Set( "g_tFire", Defaults.Black );
		material.Set( "g_vCrawls", Vector2.Zero );
		material.Set( "g_vFireGoes", Vector2.Zero );
		material.Set( "g_vShadeGoes", Vector2.Zero );
		material.Set( "g_flHoles", 1f );
		material.Set( "g_flFlows", 1f );
		material.Set( "g_flGold", 0f );
		material.Set( "g_flBright", 1f );
		return material;
	}

	Texture fireTexture;
	Texture Fire => fireTexture.IsValid() ? fireTexture : fireTexture = SkyParts.Upload( "apex_nerve_light", nerves.Value.Value.Light );

	/// <summary>Strands that are nothing but gold, with the same light going over them.</summary>
	public Material Threads
	{
		get
		{
			if ( threadMaterial.IsValid() )
				return threadMaterial;
			bool there = cloth.Value.Threads is not null;
			threadMaterial = Flowing( "apex_threads", Defaults.White, SkyParts.Upload( "apex_threads", cloth.Value.Threads ?? SkyParts.Smaller( ApexShape.Eye() ) ) );
			threadMaterial.Set( "g_flHoles", 0f );
			threadMaterial.Set( "g_flFlows", 0f );
			threadMaterial.Set( "g_vShadeGoes", there ? FireGoes : Vector2.Zero );
			threadMaterial.Set( "g_flBright", MathF.Pow( 2, ThreadsBright ) );
			return threadMaterial;
		}
	}

	/// <summary>There are no holes in those, so they'd be brighter than the rest of the gold.</summary>
	const float ThreadsBright = 0.9f, WebBright = 0.6f;

	/// <summary>The glow around an eye, one unit from its middle to its edge.</summary>
	public Model Glow => glowModel.IsValid() ? glowModel : glowModel = Model.Builder.WithName( $"mount://{PreyGameMount.Id}/apex/glow.vmdl" ).AddMesh( SkyParts.Flat( SkyParts.Glowing( "apex_glow", glow.Value, 0, additive: true ) ) ).Create();

	/// <summary>The haze behind it, as large as the glow.</summary>
	public Model Haze => hazeModel.IsValid() ? hazeModel : hazeModel = Model.Builder.WithName( $"mount://{PreyGameMount.Id}/apex/haze.vmdl" ).AddMesh( SkyParts.Flat( SkyParts.Glowing( "apex_haze", haze.Value, 0, additive: true ) ) ).Create();

	/// <summary>The hole in the sky that it comes from, and the light of all of its gold at once. How bright they are is up to whoever has one.</summary>
	public Model Hole => holeModel.IsValid() || sky.Value is null ? holeModel : holeModel = Model.Builder.WithName( $"mount://{PreyGameMount.Id}/apex/hole.vmdl" ).AddMesh( SkyParts.Flat( holeMaterial = SkyParts.Glowing( "apex_hole", sky.Value, 0, additive: true ) ) ).Create();
	public Model Burst => burstModel.IsValid() ? burstModel : burstModel = Model.Builder.WithName( $"mount://{PreyGameMount.Id}/apex/burst.vmdl" ).AddMesh( SkyParts.Flat( burstMaterial = SkyParts.Glowing( "apex_burst", burst.Value, 0, additive: true ) ) ).Create();

	public void Shine( float hole, float burst )
	{
		holeMaterial?.Set( "g_flSelfIllumScale", hole );
		burstMaterial?.Set( "g_flSelfIllumScale", burst );
		// Each 1 more doubles it
		if ( cloth.Value?.Web is not null )
			hideMaterial?.Set( "g_flGold", MathF.Pow( 2, WebBright + burst * 3 ) );
		threadMaterial?.Set( "g_flBright", MathF.Pow( 2, ThreadsBright + burst * 3 ) );
		nerveMaterial?.Set( "g_flBright", MathF.Pow( 2, NervesBright + burst * 3 ) );
	}

	/// <summary>A part of a head whose folds move.</summary>
	public sealed record Moving( ApexShape.Corner[] Corners, System.Numerics.Vector3[] Places, Vertex[] Vertices, ApexFlesh Object );

	Material Of( ApexShape.Part part ) => part.Material switch { ApexShape.EyeMaterial => EyeLight, ApexShape.StrandMaterial => Strands, _ => Cut( part.Material ) };

	/// <summary>Any thread.</summary>
	static Vertex[] Dress( ApexShape.Part part )
	{
		var vertices = new Vertex[part.Corners.Length];
		for ( int i = 0; i < vertices.Length; i++ )
		{
			ref readonly var its = ref part.Corners[i];
			vertices[i] = Dress( its, false );
			vertices[i].Position = its.Position;
			// Its eyes are held still, and so is what's around them
			var at = its.Position;
			float free = part.Material == ApexShape.EyeMaterial ? 0 : Math.Clamp( (ApexShape.Eyes.Min( x => System.Numerics.Vector3.Distance( x, at ) ) - 20) / 90, 0, 1 );
			vertices[i].Flow = new( Carried * 0.6f * free, 1, Ripples * 0.6f * free, 0 );
		}
		return vertices;
	}

	/// <summary>Its head, in its own metres, as something that moves.</summary>
	public List<Moving> Head( SceneWorld world )
	{
		var result = new List<Moving>();
		foreach ( var part in head.Value ?? new() )
		{
			var vertices = Dress( part );
			result.Add( new( part.Corners, new System.Numerics.Vector3[vertices.Length], vertices, new( world, Of( part ), vertices, part.Indices, threads: (part.Golden, part.Golden is null ? null : Threads) ) ) );
		}
		return result;
	}

	/// <summary>Adds its head, turned and where it's told, to a model.</summary>
	public void AddHead( ModelBuilder builder, Vector3 at, in ApexShape.Pose pose, float scale )
	{
		foreach ( var part in head.Value ?? new() )
		{
			var vertices = Dress( part );
			for ( int i = 0; i < vertices.Length; i++ )
			{
				vertices[i].Position = at + (Vector3)(pose.At + System.Numerics.Vector3.Transform( part.Corners[i].Position, pose.Turn )) * scale;
				vertices[i].Flow.y = 1 / scale;
			}
			Add( builder, Of( part ), vertices, part.Indices, part.Golden );
		}
	}

	/// <summary>Adds something to a model, and its golden strands.</summary>
	public void Add( ModelBuilder builder, Material material, Vertex[] vertices, IReadOnlyList<int> indices, IReadOnlyList<int> golden )
	{
		var bounds = BBox.FromPoints( vertices.Select( x => x.Position ) );
		foreach ( var (its, all) in new[] { (material, indices), (Threads, golden) } )
		{
			if ( all is not { Count: > 0 } )
				continue;
			var mesh = new Mesh( its, MeshPrimitiveType.Triangles );
			mesh.CreateVertexBuffer( vertices.Length, vertices.AsSpan() );
			mesh.CreateIndexBuffer( all.Count, all.ToArray().AsSpan() );
			mesh.Bounds = bounds;
			builder.AddMesh( mesh );
		}
	}

	/// <summary>All but where it is. Any thread.</summary>
	/// <param name="nerves">Whether it's gold that's cut out of a web, and isn't a strand.</param>
	static Vertex Dress( in ApexShape.Corner its, bool nerves )
	{
		// What light goes over the gold is in the second set of coordinates, and so is what light falls on all else
		var light = nerves ? its.Uv * ApexBody.FireSize : its.Gold >= 0 ? new System.Numerics.Vector2( its.Uv.Y, its.Uv.X ) : new System.Numerics.Vector2( its.Warmth * 0.5f, Math.Clamp( its.Shade, 0.004f, 1 ) * 0.5f );
		return new Vertex { Normal = its.Normal, Tangent = new Vector4( its.Along, 1 ), TexCoord = its.Uv, Light = light, Flow = new( Carried, 1, nerves ? 0 : Ripples, 0 ) };
	}

	/// <summary>Where in the light's picture a corner is that its eyes don't shine on.</summary>
	public static Vector2 Lit( float shade ) => new( 0.004f, Math.Clamp( shade, 0.004f, 1 ) * 0.5f );

	/// <summary>An arm as it is before it's put anywhere. Any thread.</summary>
	public static void Dress( ApexShape.Arm arm, Span<Vertex> to )
	{
		var corners = new ApexShape.Corner[arm.Corners];
		arm.Dress( corners );
		for ( int i = 0; i < corners.Length; i++ )
			to[i] = Dress( corners[i], arm.Material == ApexBody.GoldMaterial );
	}

	/// <summary>Puts them where they are now. Any thread.</summary>
	public static void Place( ReadOnlySpan<System.Numerics.Vector3> from, Span<Vertex> to, Vector3 at, float scale )
	{
		for ( int i = 0; i < from.Length; i++ )
			(to[i].Position, to[i].Flow.y) = (at + (Vector3)from[i] * scale, 1 / scale);
	}
}

/// <summary>
/// An Apex in the sky, as large as it is in the game. Each has a body of its own, whose arms drift about but which stays where it is. Its head is
/// on a neck, and goes and turns after whoever looks, and that's all it does. It comes as it does in the
/// game, once. It's behind the small figure of it that was put down, and goes when that does.
/// </summary>
[Title( "Apex Typhon" ), Category( "Prey" ), Icon( "visibility" )]
public sealed class ApexTitan : Component
{
	/// <summary>
	/// It's so far off that its body hardly moves in the sky as someone walks, and no more than this many metres would do however far they go.
	/// </summary>
	const float MostAside = 150;

	/// <summary>
	/// Its head goes much further after them, or it couldn't be seen to: how many of their metres it takes for half of the way that its neck lets it
	/// go, and how far that is to its sides, and up and down.
	/// </summary>
	const float HalfCraned = 10, CranesAside = 230, CranesUp = 110;

	/// <summary>How long its neck takes for that, in seconds, and how many degrees its head is turned to where it's going for each metre that's left.</summary>
	const float CraneTime = 1.1f, Leads = 0.6f;

	/// <summary>
	/// Metres from the middle of the haze behind it to its edge, the least that it's taken to be away for that, and how far off it's drawn, as a part
	/// of how far the camera sees.
	/// </summary>
	const float HazeSize = 900, HazeLeast = 800, HazeDepth = 0.9f;

	/// <summary>How fast its head comes around, as the part of the way that's left each second.</summary>
	const float Attention = 1.8f;

	/// <summary>And how fast the folds behind it follow.</summary>
	const float Trails = 1.1f;

	/// <summary>What its body is grown from: the same one always comes out the same.</summary>
	[Property, Sync( SyncFlags.FromHost )] public int Seed { get; set; }

	/// <summary>It has come already, and won't again when a save is loaded or someone else joins.</summary>
	[Property, Sync( SyncFlags.FromHost )] public bool Arrived { get; set; }

	/// <summary>Arms that are drawn as one.</summary>
	sealed class Group
	{
		public ApexShape.Arm[] Arms;
		public System.Numerics.Vector3[] Places;
		public ApexParts.Vertex[] Vertices;
		public ApexFlesh Object;
		public bool Busy, Done;

		/// <summary>Any thread, but one at a time.</summary>
		/// <param name="open">How far its arms have come out.</param>
		/// <param name="swim">How it swims, or null if it doesn't.</param>
		public void Bend( float time, in ApexShape.Pose head, float open, ApexSwim swim )
		{
			int at = 0;
			foreach ( var arm in Arms )
			{
				arm.Bend( time, head, Places.AsSpan( at, arm.Corners ), open, swim );
				at += arm.Corners;
			}
			ApexParts.Place( Places, Vertices, Vector3.Zero, 1 );
		}
	}

	/// <summary>What there's to be seen of it while it comes, but for itself.</summary>
	sealed class Coming
	{
		public readonly ApexArrival How;

		/// <summary>The one that swims here, and its arms.</summary>
		public readonly Flesh Swimmer, Arms;
		public SceneObject Hole;
		public bool Busy, Done, Shown;

		public sealed class Flesh
		{
			public System.Numerics.Vector3[] Places;
			public float[] Lights;
			public ApexParts.Vertex[] Vertices;
			public ApexFlesh Object;

			public Flesh( System.Numerics.Vector2[] uvs )
			{
				(Places, Lights, Vertices) = (new System.Numerics.Vector3[uvs.Length], new float[uvs.Length], new ApexParts.Vertex[uvs.Length]);
				for ( int i = 0; i < uvs.Length; i++ )
					Vertices[i] = new() { Normal = Vector3.Up, Tangent = new Vector4( 1, 0, 0, 1 ), TexCoord = uvs[i], Flow = new( 0, 1, 0, 0 ) };
			}

			public void Take()
			{
				for ( int i = 0; i < Vertices.Length; i++ )
				{
					Vertices[i].Position = Places[i];
					Vertices[i].Light = ApexParts.Lit( Lights[i] );
				}
			}
		}

		public Coming( ApexArrival how ) => (How, Swimmer, Arms) = (how, new( how.Uvs ), new( how.Reach.Uvs ));

		/// <summary>Any thread, but one at a time.</summary>
		/// <param name="body">Where its body is from whoever looks, in its own metres.</param>
		public void Bend( float time, Vector3 body, ApexSwim.Spine spine )
		{
			How.Bend( time, body, ApexSwim.At( spine, time ), Swimmer.Places, Swimmer.Lights, Arms.Places, Arms.Lights );
			if ( time < ApexArrival.Swum )
				Swimmer.Take();
			Arms.Take();
		}
	}

	/// <summary>How many of them have the game's hide, or are only strands.</summary>
	const int HideGroups = 3, StrandGroups = 2;

	readonly List<Group> groups = new();
	readonly SceneObject[] glows = new SceneObject[ApexShape.Eyes.Length];

	/// <summary>What goes along with its head.</summary>
	readonly List<Group> necks = new();
	List<ApexParts.Moving> face;
	SceneObject haze, burst;
	Coming coming;
	SoundSource sounds;
	bool faceBusy, faceDone;

	/// <summary>How it swims as it's shown, and as it's being bent for next, and the line through its body.</summary>
	ApexSwim swims, swimsNext;
	ApexSwim.Spine spine;

	/// <summary>How long ago it began to come, in seconds. Long, if that's over.</summary>
	float came = Long;
	const float Long = 1000;
	RealTimeSince sinceStart;
	Rotation? looks;
	Rotation trails;
	Vector3 craned, craning;
	int grown, run, turnOf;

	/// <summary>Which way its head is turned, for looking into.</summary>
	internal Rotation Looks => looks ?? Rotation.Identity;
	internal Transform Placed { get; private set; }

	/// <summary>Where its head is from its middle, in its own metres.</summary>
	internal Vector3 Craned => craned;
	internal int Bends { get; private set; }

	/// <summary>How far on it is with coming, for looking into, and for having it begin at some point.</summary>
	internal float Came { get => came; set => came = value; }
	internal bool Grown => face is not null;

	protected override void OnStart()
	{
		if ( Networking.IsHost && !IsProxy && Seed == 0 )
			Seed = Game.Random.Int( 1, int.MaxValue - 1 );
		sinceStart = 0;
		ShowFigure();
	}

	protected override void OnUpdate()
	{
		// It takes a while to be made ready, and that isn't known here
		if ( Networking.IsHost && !IsProxy && !Arrived && (came < Long ? came > ApexArrival.Over : sinceStart > ApexArrival.Over + 30) )
			Arrived = true;
		sounds?.Update();
	}

	async void ShowFigure()
	{
		var renderer = GetComponent<ModelRenderer>();
		if ( !renderer.IsValid() || Application.IsHeadless )
			return;
		if ( PreyGameMount.Current?.Apex is { } parts )
			await GameTask.RunInThreadAsync( () => parts.Prepare() );
		await GameTask.MainThread();
		var model = await Model.LoadAsync( PreyGameMount.ApexUri );
		if ( renderer.IsValid() )
			renderer.Model = model;
	}

	protected override void OnDisabled() => Clear();

	void Clear()
	{
		run++;
		grown = 0;
		foreach ( var group in groups.Concat( necks ) )
			group.Object.Remove();
		groups.Clear();
		necks.Clear();
		for ( int i = 0; i < glows.Length; i++ )
		{
			glows[i]?.Delete();
			glows[i] = null;
		}
		foreach ( var part in face ?? new() )
			part.Object.Remove();
		haze?.Delete();
		burst?.Delete();
		haze = burst = null;
		faceBusy = faceDone = false;
		Leave();
		sounds?.Stop( 0.4f );
		sounds = null;
		came = Long;
		face = null;
		screamed = false;
		(swims, swimsNext, spine) = (null, null, null);
		looks = null;
		craned = craning = default;
	}

	/// <summary>All that it came with is gone.</summary>
	void Leave()
	{
		coming?.Swimmer.Object.Remove();
		coming?.Arms.Object.Remove();
		coming?.Hole?.Delete();
		coming = null;
	}

	int played;

	/// <summary>Whether it has screamed, how long whoever sees it is afraid of that, in seconds, and how much that shakes them.</summary>
	bool screamed;
	const float Frightens = 7, Shakes = 0.55f;
	static readonly (float At, string Event)[] cues =
	{
		(ApexArrival.Opens, "INTRO"), (ApexArrival.Tone, "TonalChange"), (ApexArrival.Rushes, "ApexRushIn"), (ApexArrival.Lights, "MegaBlast"),
	};

	async Task Grow( ApexParts parts )
	{
		int mine = run, seed = grown;
		float time = Time.Now;
		Coming comes = null;
		ApexSwim.Spine its = null;
		ApexSwim swim = null;
		bool arrives = !Arrived;
		// It doesn't come before it can be heard
		var reading = arrives ? PreyGameMount.Current?.GetSounds() : null;
		var made = await GameTask.RunInThreadAsync( () =>
		{
			if ( !parts.Prepare() )
				return null;
			if ( arrives && parts.PrepareHole() && parts.ArrivalOf( seed ) is { } how )
			{
				comes = new Coming( how );
				comes.Bend( 0, ApexArrival.Body( 0 ), null );
			}
			var grows = ApexShape.Grow( seed, parts.Limbs, parts.Body );
			its = grows[0].Spine;
			swim = arrives ? ApexSwim.At( its, ApexArrival.Rises ) : null;
			// About as much for each of them
			var all = grows.ToLookup( x => (x.Hide, x.Follows, x.Material) );
			var result = new List<List<ApexShape.Arm>>();
			void Share( IEnumerable<ApexShape.Arm> arms, int among )
			{
				var shares = Enumerable.Range( 0, among ).Select( x => new List<ApexShape.Arm>() ).ToArray();
				foreach ( var arm in arms.OrderByDescending( x => x.Corners ) )
					shares.MinBy( x => x.Sum( y => y.Corners ) ).Add( arm );
				result.AddRange( shares.Where( x => x.Count > 0 ) );
			}
			Share( all[(true, false, -1)], HideGroups );
			Share( all[(false, false, -1)], StrandGroups );
			foreach ( var some in all.Where( x => x.Key.Follows || x.Key.Material >= 0 ) )
				Share( some, 1 );
			return result.Select( arms =>
			{
				int count = arms.Sum( x => x.Corners );
				var group = new Group { Arms = arms.ToArray(), Places = new System.Numerics.Vector3[count], Vertices = new ApexParts.Vertex[count] };
				int at = 0;
				foreach ( var arm in arms )
				{
					ApexParts.Dress( arm, group.Vertices.AsSpan( at, arm.Corners ) );
					at += arm.Corners;
				}
				group.Bend( time, ApexShape.Rest, arrives ? ApexArrival.Out( ApexArrival.Rises ) : 1, swim );
				return group;
			} ).ToArray();
		} );
		var shelf = reading is null ? null : await reading;
		if ( made is null || !IsValid || mine != run )
			return;

		SceneObject Create( Model model ) => new( Scene.SceneWorld, model ) { RenderingEnabled = false, Flags = { CastShadows = false } };
		foreach ( var group in made )
		{
			var indices = new List<int>();
			var golden = new List<int>();
			int first = 0;
			foreach ( var arm in group.Arms )
			{
				foreach ( int index in arm.Indices )
					indices.Add( first + index );
				foreach ( int index in arm.GoldIndices )
					golden.Add( first + index );
				first += arm.Corners;
			}
			var (material, light) = parts.Of( group.Arms[0] );
			group.Object = new( Scene.SceneWorld, material, group.Vertices, indices.ToArray(), light, (golden.ToArray(), parts.Threads) );
			(group.Arms[0].Follows ? necks : groups).Add( group );
		}
		(spine, swims, swimsNext) = (its, swim, swim);
		// One that went in the middle of its coming may have left it bright
		parts.Shine( 0, 0 );
		haze = Create( parts.Haze );
		face = parts.Head( Scene.SceneWorld );
		for ( int i = 0; i < glows.Length; i++ )
			glows[i] = Create( parts.Glow );
		if ( !arrives )
			return;

		burst = Create( parts.Burst );
		// Without the game's scene it just comes up
		came = comes is null ? ApexArrival.Rises : 0;
		if ( comes is null )
			return;
		comes.Swimmer.Object = new( Scene.SceneWorld, parts.Hide, comes.Swimmer.Vertices, comes.How.Indices );
		comes.Arms.Object = new( Scene.SceneWorld, parts.Hide, comes.Arms.Vertices, comes.How.Reach.Indices );
		comes.Hole = Create( parts.Hole );
		coming = comes;
		sounds = shelf is null ? null : new SoundSource( shelf );
		played = 0;
	}

	/// <summary>It cries out as its gold lights up, and that's felt by everyone who sees it, each on their own machine.</summary>
	void Scream( bool shows )
	{
		if ( screamed || came < ApexArrival.Lights || came > ApexArrival.Lights + 2 )
			return;
		screamed = true;
		if ( shows )
			TyphonDread.Feel( Scene, Frightens, Shakes );
	}

	async Task Bend( Coming which, float time, Vector3 body )
	{
		which.Busy = true;
		var its = spine;
		await GameTask.RunInThreadAsync( () => which.Bend( time, body, its ) );
		which.Done = true;
	}

	/// <summary>Everything that comes with it, but for itself.</summary>
	/// <param name="body">Where its body is from whoever looks, in metres and turned as it is.</param>
	void Come( CameraComponent camera, Rotation facing, Vector3 body, bool shows )
	{
		if ( came > ApexArrival.Over || PreyGameMount.Current?.Apex is not { } parts )
		{
			Leave();
			if ( Networking.IsHost && !IsProxy )
				Arrived = true;
			if ( came < Long && sounds?.Active != true )
				(came, sounds) = (Long, null);
			return;
		}
		if ( coming is null )
			return;
		if ( coming.Done )
		{
			if ( came < ApexArrival.Swum )
				coming.Swimmer.Object.Write( coming.Swimmer.Vertices );
			coming.Arms.Object.Write( coming.Arms.Vertices );
			(coming.Busy, coming.Done, coming.Shown) = (false, false, true);
		}
		if ( !coming.Busy )
			_ = Bend( coming, came, body );
		var eye = camera.WorldPosition;
		// It's all around whoever looks
		var around = new Transform( eye, facing, camera.ZFar );
		coming.Swimmer.Object.Show( shows && coming.Shown && came > ApexArrival.Comes && came < ApexArrival.Swum, around );
		coming.Arms.Object.Show( shows && coming.Shown && came > ApexArrival.Reaches && came < ApexArrival.TakenIn, around );

		var (wide, there) = ApexArrival.Hole( came );
		coming.Hole.RenderingEnabled = shows && there > 0.01f;
		var way = facing * (Vector3)ApexArrival.HoleWay;
		float far = camera.ZFar * 0.86f;
		// It turns as it opens
		coming.Hole.Transform = new Transform( eye + way * far, Rotation.LookAt( way ) * Rotation.FromRoll( 40 - came * 3.5f ), far * MathF.Tan( (ApexArrival.HoleSize * wide).DegreeToRadian() ) );
		parts.Shine( there, ApexArrival.Flash( came ) );
	}

	/// <summary>The folds of its head and what's golden on it.</summary>
	async Task Trail( System.Numerics.Quaternion behind, float time )
	{
		faceBusy = true;
		var parts = face;
		int mine = run;
		await GameTask.RunInThreadAsync( () =>
		{
			foreach ( var part in parts )
			{
				ApexShape.Trail( part.Corners, behind, time, part.Places );
				ApexParts.Place( part.Places, part.Vertices, Vector3.Zero, 1 );
			}
		} );
		if ( mine == run )
			faceDone = true;
	}

	async Task Bend( Group group, float open, ApexSwim swim )
	{
		group.Busy = true;
		float time = Time.Now;
		await GameTask.RunInThreadAsync( () => group.Bend( time, ApexShape.Rest, open, swim ) );
		group.Done = true;
	}

	protected override void OnPreRender()
	{
		if ( Seed != grown )
		{
			Clear();
			grown = Seed;
			if ( Seed != 0 && PreyGameMount.Current?.Apex is { } parts )
				_ = Grow( parts );
		}
		if ( face is null || Scene.Camera is not { } camera )
			return;

		bool shows = !Scene.GetAllComponents<StationSky>().Any( x => x.Hidden );
		// It faces the way that its figure does, and is behind it: closer at first, for a better look
		var facing = Rotation.FromYaw( WorldRotation.Yaw() );
		var eye = camera.WorldPosition;
		var aside = (eye - WorldPosition) / Space.Metre;
		var theirs = facing.Inverse * aside;
		aside *= MostAside / (aside.Length + MostAside);
		var body = (Vector3)ApexArrival.Body( came ) - facing.Inverse * aside;
		if ( came < Long )
		{
			came += MathF.Min( Time.Delta, 0.1f );
			Scream( shows );
			if ( sounds is not null )
			{
				sounds.Position = camera.WorldPosition + (facing.Backward + Vector3.Up * 0.4f) * 60;
				// It isn't to be heard where it can't be seen
				sounds.Loudness = shows ? 1 : 0.25f;
				while ( played < cues.Length && came >= cues[played].At )
				{
					// Not what should have been heard long ago
					if ( came - cues[played].At < 2 )
						sounds.Play( "Play_Evnt_Arboretum_apex_" + cues[played].Event );
					played++;
				}
			}
			Come( camera, facing, body, shows );
		}
		bool over = came >= ApexArrival.Over;
		float open = over ? 1 : ApexArrival.Out( came ), flash = over ? 0 : ApexArrival.Flash( came ), inspects = over ? 0 : ApexArrival.Inspects( came );
		shows &= over || came > ApexArrival.Rises;
		if ( !shows )
		{
			foreach ( var group in groups.Concat( necks ) )
				group.Object.Show( false, Placed );
		}
		foreach ( var part in face )
			part.Object.RenderingEnabled = shows;
		haze.RenderingEnabled = shows;
		foreach ( var glow in glows )
			glow.RenderingEnabled = shows;
		if ( burst is not null )
			burst.RenderingEnabled = shows && flash > 0.01f;
		if ( !shows )
			return;

		// However far off it is, it's drawn as far off as always
		float away = body.Length, scale = camera.ZFar * ApexArrival.Depth / away;
		var to = facing * body;
		var at = eye + to * scale;
		// It's turned as it swims, and all of it with it
		static Rotation Its( System.Numerics.Quaternion x ) => new( x.X, x.Y, x.Z, x.W );
		var carried = over ? facing : facing * Its( ApexArrival.Turned( came ) );
		Placed = new Transform( at, carried, scale );
		foreach ( var group in groups.Concat( necks ) )
			group.Object.Show( true, Placed );

		// While it swims all of it has to be bent for the same moment, or it would come apart
		if ( !over || swims is not null || swimsNext is not null )
		{
			if ( groups.All( x => x.Done || !x.Busy ) )
			{
				foreach ( var group in groups.Where( x => x.Done ) )
				{
					group.Object.Write( group.Vertices );
					group.Done = group.Busy = false;
					Bends++;
				}
				(swims, swimsNext) = (swimsNext, over ? null : ApexSwim.At( spine, came ));
				foreach ( var group in groups )
					_ = Bend( group, open, swimsNext );
			}
		}

		// Behind all of its arms, and as much larger
		haze.Transform = new Transform( eye + to.Normal * camera.ZFar * HazeDepth, Rotation.LookAt( to.Normal ), camera.ZFar * HazeDepth * HazeSize / MathF.Max( away, HazeLeast ) );

		// Its neck takes its head along with them, and is never quite still
		float time = Time.Now, delta = MathF.Min( Time.Delta, 0.1f );
		static float Goes( float theirs, float most ) => theirs / (MathF.Abs( theirs ) + HalfCraned) * most;
		var wanted = new Vector3( 14 * MathF.Sin( time * 0.31f ), Goes( theirs.y, CranesAside ) + 16 * MathF.Sin( time * 0.43f + 1 ), Goes( theirs.z, CranesUp ) + 13 * MathF.Sin( time * 0.57f + 2 ) );
		// While it's close it leans in to them, and looks at them from one side and then from the other
		wanted = Vector3.Lerp( wanted, new Vector3( 125 + 40 * MathF.Sin( came * 0.9f ), wanted.y * 0.5f + 85 * MathF.Sin( came * 0.62f ), -75 + 40 * MathF.Sin( came * 0.8f + 1 ) ), inspects );
		craned = Vector3.SmoothDamp( craned, wanted, ref craning, CraneTime, delta );
		var its = (Vector3)ApexShape.Rest.At + craned;
		var headAt = at + carried * (swims is null ? its : (Vector3)swims.Put( its, 0 )) * scale;

		// It turns to where it's going first, and to whoever it's after when it's there
		var left = wanted - craned;
		var look = Rotation.LookAt( facing.Inverse * (eye - headAt) ).Angles();
		look.yaw += Math.Clamp( left.y * Leads, -40, 40 );
		look.pitch -= Math.Clamp( left.z * Leads, -16, 16 );
		look.roll = -craned.y / CranesAside * (11 + 24 * inspects);
		var turn = facing * look.ToRotation();
		if ( looks is { } before )
			looks = Rotation.Slerp( before, turn, 1 - MathF.Exp( -delta * Attention ) );
		else
			looks = trails = turn;
		trails = Rotation.Slerp( trails, Looks, 1 - MathF.Exp( -delta * Trails ) );
		foreach ( var part in face )
			part.Object.Transform = new Transform( headAt, Looks, scale );
		static System.Numerics.Quaternion Plain( Rotation x ) => new( x.x, x.y, x.z, x.w );
		var behindIt = Plain( Looks.Inverse * trails );
		if ( faceDone )
		{
			foreach ( var part in face )
				part.Object.Write( part.Vertices );
			faceBusy = faceDone = false;
		}
		if ( !faceBusy )
			_ = Trail( behindIt, time );
		if ( burst is not null && flash > 0 )
		{
			// Behind its body, but not as far as the haze
			float far = MathF.Min( ApexArrival.Depth * (away + 500) / away, HazeDepth - 0.02f ) * camera.ZFar;
			burst.Transform = new Transform( eye + to.Normal * far, Rotation.LookAt( to.Normal ), far * (900 + 700 * flash) / (away + 500) );
		}
		// At once, for it to end where the head is
		foreach ( var neck in necks )
		{
			neck.Bend( time, new( its, Plain( carried.Inverse * Looks ) ), 1, swims );
			neck.Object.Write( neck.Vertices );
		}
		for ( int i = 0; i < glows.Length; i++ )
		{
			var from = headAt + Looks * ((Vector3)ApexShape.Eyes[i] * scale);
			var back = (eye - from).Normal;
			glows[i].Transform = new Transform( from + back * 12 * scale, Rotation.LookAt( -back ), 68 * scale );
		}

		// Its arms only drift, so one of its groups a frame will do once they're out
		int most = over && swims is null && swimsNext is null ? 1 : 0;
		for ( int i = 0; i < groups.Count && most > 0; i++ )
		{
			var group = groups[turnOf++ % groups.Count];
			if ( group.Busy && !group.Done )
				continue;
			if ( group.Done )
			{
				group.Object.Write( group.Vertices );
				group.Done = group.Busy = false;
				Bends++;
				most--;
			}
			_ = Bend( group, open, null );
		}
	}
}

/// <summary>The small figure that an Apex in the sky is put there with.</summary>
internal sealed class ApexFigure : ResourceLoader<PreyGameMount>
{
	const float Scale = 0.032f;

	/// <summary>How far up the middle of it is, and how large what can be taken hold of is.</summary>
	public const float Up = 26, Radius = 13, HeadRadius = 8;
	public static Vector3 HeadCenter => Vector3.Up * Up + (Vector3)ApexShape.Rest.At * Scale + Vector3.Forward * 3;

	protected override async Task<object> LoadAsync()
	{
		var parts = Host.Apex;
		if ( ThreadSafe.IsMainThread )
			return Create( parts );
		parts.Prepare();
		await GameTask.MainThread();
		return Create( parts );
	}

	object Create( ApexParts parts )
	{
		var center = Vector3.Up * Up;
		var builder = Model.Builder.WithName( Path );
		// It's seen from above, so its head is up
		var pose = ApexShape.Rest with { Turn = System.Numerics.Quaternion.CreateFromAxisAngle( System.Numerics.Vector3.UnitY, -0.35f ) };
		foreach ( var arm in ApexShape.Grow( 1, parts.Limbs, parts.Body, 2.6f ) )
		{
			var places = new System.Numerics.Vector3[arm.Corners];
			var vertices = new ApexParts.Vertex[arm.Corners];
			ApexParts.Dress( arm, vertices );
			arm.Bend( 0, pose, places );
			ApexParts.Place( places, vertices, center, Scale );
			parts.Add( builder, parts.Of( arm ).Its, vertices, arm.Indices, arm.GoldIndices );
		}
		parts.AddHead( builder, center, pose, Scale );
		return builder.AddCollisionSphere( Radius, center ).AddCollisionSphere( HeadRadius, HeadCenter ).Create();
	}
}

/// <summary>The Apex as something to spawn.</summary>
internal sealed class ApexPrefab : ResourceLoader<PreyGameMount>
{
	public ApexPrefab() => Tags.Add( "item" );

	protected override object Load()
	{
		var builder = new PrefabBuilder()
			.WithName( Path )
			.WithMetadata( "Title", "Apex Typhon (Sky)" )
			.WithMetadata( "Group", "Apex Typhon" )
			.WithMetadata( "PreviewModel", PreyGameMount.ApexUri );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			// Other mods' scene systems may have put something of their own in here first, which would become the prefab
			foreach ( var stray in Game.ActiveScene.Children.ToArray() )
				stray.DestroyImmediate();

			var root = new GameObject( false, "Apex Typhon" ) { NetworkMode = NetworkMode.Object };
			root.Tags.Add( "removable", "prey_apex" );
			root.AddComponent<ModelRenderer>().RenderType = ModelRenderer.ShadowRenderType.Off;
			var ball = root.AddComponent<SphereCollider>();
			ball.Center = Vector3.Up * ApexFigure.Up;
			ball.Radius = ApexFigure.Radius;
			var top = root.AddComponent<SphereCollider>();
			top.Center = ApexFigure.HeadCenter;
			top.Radius = ApexFigure.HeadRadius;
			root.AddComponent<ApexTitan>();
			root.Enabled = true;
		}

		return builder.Create();
	}
}
