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
	}

	readonly PreyGameMount host;
	readonly Lazy<List<ApexShape.Part>> head;
	readonly Lazy<Pixels> skin, light, eye, glow, haze, sky, burst;
	readonly Lazy<(ApexHide.Limbs Limbs, ShapeRecording Recording)> recorded;
	readonly Lazy<List<Pixels>> hide, gold;

	/// <summary>What each part of its head is cut out of, in all of its sizes.</summary>
	readonly Lazy<List<Pixels>[]> strands;
	readonly Dictionary<int, Material> cut = new();
	Material skinMaterial, eyeMaterial, hideMaterial, goldMaterial;
	Texture lightTexture;
	Model glowModel, hazeModel, holeModel, burstModel;
	Material holeMaterial, burstMaterial;

	public ApexParts( PreyGameMount host )
	{
		this.host = host;
		head = new( () => ApexShape.ReadHead( path => host.Files.Read( path ) ) );
		skin = new( ApexShape.Skin );
		light = new( ApexShape.Light );
		eye = new( ApexShape.Eye );
		glow = new( ApexShape.Glow );
		haze = new( ApexShape.Haze );
		burst = new( ApexShape.Burst );
		sky = new( () => ApexArrival.Sky( path => host.Files.Read( path ) ) );
		recorded = new( ReadRecording );
		hide = new( () => ApexHide.Strands( path => host.Files.Read( path ) ) is { } pixels ? ApexShape.Sizes( pixels ) : null );
		gold = new( () => ApexHide.Glints( path => host.Files.Read( path ) ) is { } pixels ? SkyParts.Smaller( pixels ) : null );
		strands = new( ReadStrands );
	}

	List<Pixels>[] ReadStrands()
	{
		if ( host.Files.Read( ApexShape.HeadMaterials ) is not { } data )
			return Array.Empty<List<Pixels>>();
		var materials = MaterialFile.Read( data, ApexShape.HeadMaterials );
		var used = (head.Value ?? new()).Select( x => x.Material ).ToHashSet();
		return materials.Select( ( x, i ) =>
			i != ApexShape.EyeMaterial && used.Contains( i ) && x.Maps.TryGetValue( "Diffuse", out var map ) && (ApexHide.Strands( host.Files.Read, map.Path, x.AlphaTest, 1 ) ?? ApexShape.Strands( DdsFile.Read( host.Files.Read, map.Path, 1024 ), x.AlphaTest )) is { } pixels ? ApexShape.Sizes( pixels ) : null ).ToArray();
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
	public ApexArrival ArrivalOf( int seed ) => hide.Value is not null && recorded.Value is { Limbs: { } limbs, Recording: { } recording } ? new( recording, limbs, seed ) : null;

	/// <summary>What its body is made of, or null if that isn't there. The same goes for it.</summary>
	public ApexHide.Limbs Limbs => hide.Value is null ? null : recorded.Value.Limbs;
	public bool PrepareHole() => sky.Value is not null && burst.Value is not null;

	/// <summary>Whether the game has its head.</summary>
	public static bool IsThere( PreyGameMount host ) => host.Files.Exists( ApexShape.HeadFile );

	/// <summary>Reads and paints everything ahead. Any thread.</summary>
	public bool Prepare()
	{
		if ( hide.Value is not null )
			_ = (recorded.Value, gold.Value);
		return head.Value is not null && strands.Value is not null && skin.Value is not null && light.Value is not null && eye.Value is not null && glow.Value is not null && haze.Value is not null;
	}

	/// <summary>Main thread only, as is all that follows.</summary>
	public Material Skin => skinMaterial.IsValid() ? skinMaterial : skinMaterial = PaintSkin();
	Material EyeLight => eyeMaterial.IsValid() ? eyeMaterial : eyeMaterial = SkyParts.Glowing( "apex_eyes", eye.Value, 1.2f, twoSided: true );

	Material PaintSkin()
	{
		var texture = SkyParts.Upload( "apex_skin", ApexShape.SkinSizes( skin.Value ) );
		return SkyParts.SelfLit( "apex_skin", texture, texture, 0, twoSided: true );
	}

	/// <summary>One of the head's materials: strands cut out of it, and the light on them in the second set of coordinates.</summary>
	Material Cut( int which )
	{
		if ( cut.TryGetValue( which, out var made ) && made.IsValid() )
			return made;
		if ( strands.Value.ElementAtOrDefault( which ) is not { } sizes )
			return Skin;
		return cut[which] = CutOut( $"apex_strands_{which}", sizes );
	}

	/// <summary>What its arms and its trunk are covered with: the same, but for that it crawls along them.</summary>
	public Material Hide
	{
		get
		{
			if ( hideMaterial.IsValid() )
				return hideMaterial;
			hideMaterial = CutOut( "apex_hide", hide.Value );
			hideMaterial.Set( "g_vTexCoordScrollSpeed", new Vector2( 0, ApexHide.Crawls ) );
			return hideMaterial;
		}
	}

	/// <summary>The gold that runs over that, only where there's any of it. Null if there's none.</summary>
	public Material Gold
	{
		get
		{
			if ( goldMaterial.IsValid() || gold.Value is null )
				return goldMaterial;
			goldMaterial = SkyParts.SelfLit( "apex_gold", SkyParts.Upload( "apex_gold_shape", hide.Value ), SkyParts.Upload( "apex_gold", gold.Value ), GoldBright, additive: true, twoSided: true );
			goldMaterial.Set( "g_vTexCoordScrollSpeed", new Vector2( 0, ApexHide.Crawls ) );
			goldMaterial.Set( "g_vSelfIllumScrollSpeed", new Vector2( 0, -ApexHide.GoldRuns ) );
			return goldMaterial;
		}
	}

	/// <summary>How bright its gold is most of the time. It gets darker with how far off it is, as it's in thin lines.</summary>
	const float GoldBright = 1.3f;

	Material CutOut( string name, List<Pixels> sizes )
	{
		if ( !lightTexture.IsValid() )
			lightTexture = SkyParts.Upload( "apex_light", SkyParts.Smaller( light.Value ) );
		var material = SkyParts.SelfLit( name, SkyParts.Upload( name, sizes ), lightTexture, 0, twoSided: true );
		// The light on it is multiplied by how round its strands are
		material.Set( "g_vColorTint", Vector3.One );
		material.Set( "g_flSelfIllumAlbedoFactor", 1f );
		material.SetFeature( "F_ALPHA_TEST", 1 );
		material.Set( "g_flAlphaTestReference", 0.5f );
		material.SetFeature( "F_SECONDARY_UV", 1 );
		material.Set( "g_bUseSecondaryUvForSelfIllum", 1 );
		return material;
	}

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
		// The scale goes no higher than 1. This doubles it for each 1 more
		goldMaterial?.Set( "g_flSelfIllumBrightness", GoldBright + burst * 3.4f );
	}

	/// <summary>A part of a head whose folds move.</summary>
	public sealed record Moving( ApexShape.Corner[] Corners, System.Numerics.Vector3[] Places, Vertex[] Vertices, ApexFlesh Object, (int Corner, float Along)[] Golds );

	Material Of( ApexShape.Part part ) => part.Material switch { ApexShape.EyeMaterial => EyeLight, ApexShape.StrandMaterial => Skin, _ => Cut( part.Material ) };

	/// <summary>Any thread.</summary>
	static Vertex[] Dress( ApexShape.Part part )
	{
		var vertices = new Vertex[part.Corners.Length];
		for ( int i = 0; i < vertices.Length; i++ )
		{
			ref readonly var its = ref part.Corners[i];
			vertices[i] = Dress( its );
			vertices[i].Position = its.Position;
			// Its strands are cut out where the game has them, and lit by the other set
			if ( part.Material == ApexShape.StrandMaterial )
				continue;
			vertices[i].TexCoord = its.Uv;
			vertices[i].Light = new Vector2( its.Warmth * 0.5f, vertices[i].Light.y );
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
			result.Add( new( part.Corners, new System.Numerics.Vector3[vertices.Length], vertices, new( world, Of( part ), vertices, part.Indices ), GoldOf( part.Corners ) ) );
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
				vertices[i].Position = at + (Vector3)(pose.At + System.Numerics.Vector3.Transform( part.Corners[i].Position, pose.Turn )) * scale;
			builder.AddMesh( Create( Of( part ), vertices, part.Indices, BBox.FromPoints( vertices.Select( x => x.Position ) ) ) );
		}
	}

	public static Mesh Create( Material material, Vertex[] vertices, int[] indices, BBox bounds )
	{
		var mesh = new Mesh( material, MeshPrimitiveType.Triangles );
		mesh.CreateVertexBuffer( vertices.Length, vertices.AsSpan() );
		mesh.CreateIndexBuffer( indices.Length, indices.AsSpan() );
		mesh.Bounds = bounds;
		return mesh;
	}

	/// <summary>All but where it is. Any thread.</summary>
	static Vertex Dress( in ApexShape.Corner its )
	{
		// What light it catches is in its skin's picture, from the top to the middle
		var light = new Vector2( 0.5f, its.Shade * 0.5f );
		return new Vertex { Normal = its.Normal, Tangent = new Vector4( its.Along, 1 ), TexCoord = new Vector2( its.Uv.X, ApexShape.OnSkin( its.Gold < 0 ? its.Shade : ApexShape.Glimmer( its.Gold, 0, 0 ), its.Gold >= 0 ) ), Light = light };
	}

	/// <summary>Where in the light's picture a corner is that its eyes don't shine on.</summary>
	public static Vector2 Lit( float shade ) => new( 0.004f, Math.Clamp( shade, 0.004f, 1 ) * 0.5f );

	/// <summary>An arm as it is before it's put anywhere. Any thread.</summary>
	public static ApexShape.Corner[] Dress( ApexShape.Arm arm, Span<Vertex> to )
	{
		var corners = new ApexShape.Corner[arm.Corners];
		arm.Dress( corners );
		for ( int i = 0; i < corners.Length; i++ )
		{
			to[i] = Dress( corners[i] );
			if ( arm.Hide )
				(to[i].TexCoord, to[i].Light) = (corners[i].Uv, Lit( corners[i].Shade ));
		}
		return corners;
	}

	/// <summary>Those of some corners that are golden, and how far along they are.</summary>
	public static (int Corner, float Along)[] GoldOf( ReadOnlySpan<ApexShape.Corner> corners )
	{
		var result = new List<(int, float)>();
		for ( int i = 0; i < corners.Length; i++ )
		{
			if ( corners[i].Gold >= 0 )
				result.Add( (i, corners[i].Gold) );
		}
		return result.ToArray();
	}

	/// <summary>Light runs along what's golden. Any thread.</summary>
	public static void Shimmer( (int Corner, float Along)[] golds, Span<Vertex> vertices, float time, float flash )
	{
		foreach ( var (corner, along) in golds )
			vertices[corner].TexCoord.y = ApexShape.OnSkin( ApexShape.Glimmer( along, time, flash ), true );
	}

	/// <summary>Puts them where they are now. Any thread.</summary>
	public static void Place( ReadOnlySpan<System.Numerics.Vector3> from, Span<Vertex> to, Vector3 at, float scale )
	{
		for ( int i = 0; i < from.Length; i++ )
			to[i].Position = at + (Vector3)from[i] * scale;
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
		public bool Hide => Arms[0].Hide;

		/// <summary>Those of its corners that are golden, and how far along they are.</summary>
		public (int Corner, float Along)[] Golds;

		/// <summary>Any thread, but one at a time.</summary>
		/// <param name="open">How far its arms have come out.</param>
		public void Bend( float time, in ApexShape.Pose head, float open, float flash )
		{
			int at = 0;
			foreach ( var arm in Arms )
			{
				arm.Bend( time, head, Places.AsSpan( at, arm.Corners ), open );
				at += arm.Corners;
			}
			ApexParts.Place( Places, Vertices, Vector3.Zero, 1 );
			ApexParts.Shimmer( Golds, Vertices, time, flash );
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
					Vertices[i] = new() { Normal = Vector3.Up, Tangent = new Vector4( 1, 0, 0, 1 ), TexCoord = uvs[i] };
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
		public void Bend( float time, Vector3 body )
		{
			How.Bend( time, body, Swimmer.Places, Swimmer.Lights, Arms.Places, Arms.Lights );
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
	static readonly (float At, string Event)[] cues =
	{
		(ApexArrival.Opens, "INTRO"), (ApexArrival.Tone, "TonalChange"), (ApexArrival.Rushes, "ApexRushIn"), (ApexArrival.Lights, "MegaBlast"),
	};

	async Task Grow( ApexParts parts )
	{
		int mine = run, seed = grown;
		float time = Time.Now;
		Coming comes = null;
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
				comes.Bend( 0, ApexArrival.Body( 0 ) );
			}
			// About as much for each of them
			var all = ApexShape.Grow( seed, parts.Limbs ).ToLookup( x => (x.Hide, x.Follows) );
			var result = new List<List<ApexShape.Arm>>();
			void Share( IEnumerable<ApexShape.Arm> arms, int among )
			{
				var shares = Enumerable.Range( 0, among ).Select( x => new List<ApexShape.Arm>() ).ToArray();
				foreach ( var arm in arms.OrderByDescending( x => x.Corners ) )
					shares.MinBy( x => x.Sum( y => y.Corners ) ).Add( arm );
				result.AddRange( shares.Where( x => x.Count > 0 ) );
			}
			Share( all[(true, false)], HideGroups );
			Share( all[(false, false)], StrandGroups );
			Share( all[(true, true)], 1 );
			Share( all[(false, true)], 1 );
			return result.Select( arms =>
			{
				int count = arms.Sum( x => x.Corners );
				var group = new Group { Arms = arms.ToArray(), Places = new System.Numerics.Vector3[count], Vertices = new ApexParts.Vertex[count] };
				int at = 0;
				var corners = new List<ApexShape.Corner>();
				foreach ( var arm in arms )
				{
					corners.AddRange( ApexParts.Dress( arm, group.Vertices.AsSpan( at, arm.Corners ) ) );
					at += arm.Corners;
				}
				group.Golds = ApexParts.GoldOf( corners.ToArray() );
				group.Bend( time, ApexShape.Rest, arrives ? 0 : 1, 0 );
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
			int first = 0;
			foreach ( var arm in group.Arms )
			{
				foreach ( int index in arm.Indices )
					indices.Add( first + index );
				first += arm.Corners;
			}
			group.Object = new( Scene.SceneWorld, group.Hide ? parts.Hide : parts.Skin, group.Vertices, indices.ToArray(), group.Hide ? parts.Gold : null );
			(group.Arms[0].Follows ? necks : groups).Add( group );
		}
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
		comes.Swimmer.Object = new( Scene.SceneWorld, parts.Hide, comes.Swimmer.Vertices, comes.How.Indices, parts.Gold );
		comes.Arms.Object = new( Scene.SceneWorld, parts.Hide, comes.Arms.Vertices, comes.How.Reach.Indices, parts.Gold );
		comes.Hole = Create( parts.Hole );
		coming = comes;
		sounds = shelf is null ? null : new SoundSource( shelf );
		played = 0;
	}

	async Task Bend( Coming which, float time, Vector3 body )
	{
		which.Busy = true;
		await GameTask.RunInThreadAsync( () => which.Bend( time, body ) );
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
		coming.Swimmer.Object.Show( shows && coming.Shown && came > ApexArrival.Comes && came < ApexArrival.Swum, around, eye );
		coming.Arms.Object.Show( shows && coming.Shown && came > ApexArrival.Reaches && came < ApexArrival.TakenIn, around, eye );

		var (wide, there) = ApexArrival.Hole( came );
		coming.Hole.RenderingEnabled = shows && there > 0.01f;
		var way = facing * (Vector3)ApexArrival.HoleWay;
		float far = camera.ZFar * 0.86f;
		// It turns as it opens
		coming.Hole.Transform = new Transform( eye + way * far, Rotation.LookAt( way ) * Rotation.FromRoll( 40 - came * 3.5f ), far * MathF.Tan( (ApexArrival.HoleSize * wide).DegreeToRadian() ) );
		parts.Shine( there, ApexArrival.Flash( came ) );
	}

	/// <summary>The folds of its head and what's golden on it.</summary>
	async Task Trail( System.Numerics.Quaternion behind, float time, float flash )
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
				ApexParts.Shimmer( part.Golds, part.Vertices, time, flash );
			}
		} );
		if ( mine == run )
			faceDone = true;
	}

	async Task Bend( Group group, float open, float flash )
	{
		group.Busy = true;
		float time = Time.Now;
		await GameTask.RunInThreadAsync( () => group.Bend( time, ApexShape.Rest, open, flash ) );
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
				group.Object.Show( false, Placed, default );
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
		Placed = new Transform( at, facing, scale );
		foreach ( var group in groups.Concat( necks ) )
			group.Object.Show( true, Placed, eye );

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
		var headAt = at + facing * its * scale;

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
			_ = Trail( behindIt, time, flash );
		if ( burst is not null && flash > 0 )
		{
			// Behind its body, but not as far as the haze
			float far = MathF.Min( ApexArrival.Depth * (away + 500) / away, HazeDepth - 0.02f ) * camera.ZFar;
			burst.Transform = new Transform( eye + to.Normal * far, Rotation.LookAt( to.Normal ), far * (900 + 700 * flash) / (away + 500) );
		}
		// At once, for it to end where the head is
		foreach ( var neck in necks )
		{
			neck.Bend( time, new( its, Plain( facing.Inverse * Looks ) ), 1, flash );
			neck.Object.Write( neck.Vertices );
		}
		for ( int i = 0; i < glows.Length; i++ )
		{
			var from = headAt + Looks * ((Vector3)ApexShape.Eyes[i] * scale);
			var back = (eye - from).Normal;
			glows[i].Transform = new Transform( from + back * 12 * scale, Rotation.LookAt( -back ), 68 * scale );
		}

		// Its arms only drift, so one of its groups a frame will do once they're out
		int most = over ? 1 : groups.Count;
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
			_ = Bend( group, open, flash );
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
		foreach ( var arm in ApexShape.Grow( 1, parts.Limbs, 2.6f ) )
		{
			var places = new System.Numerics.Vector3[arm.Corners];
			var vertices = new ApexParts.Vertex[arm.Corners];
			ApexParts.Dress( arm, vertices );
			arm.Bend( 0, pose, places );
			ApexParts.Place( places, vertices, center, Scale );
			builder.AddMesh( ApexParts.Create( arm.Hide ? parts.Hide : parts.Skin, vertices, arm.Indices.ToArray(), BBox.FromPoints( vertices.Select( x => x.Position ) ) ) );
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
