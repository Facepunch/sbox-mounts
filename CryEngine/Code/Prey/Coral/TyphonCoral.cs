using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Diagnostics;
using Sandbox.Mounting;
using Prey.Audio;

namespace Prey;

/// <summary>
/// The Typhon's coral. Once spawned it grows over the whole map, and then stays the way it is. There's one to a map: the
/// next takes the place of the last. All of it goes when this does.
/// </summary>
[Title( "Typhon Coral" ), Category( "Prey" ), Icon( "hub" )]
public sealed class TyphonCoral : Component
{
	/// <summary>Seconds it takes to reach the end of the map.</summary>
	const float GrowTime = 9;

	/// <summary>Seconds for each part to come up.</summary>
	const float FadeTime = 1.8f;

	/// <summary>Most of a frame that finding its way may take, in milliseconds.</summary>
	const double Share = 2.5;

	const int MostLights = 14;

	/// <summary>What it's grown by: the same one on the same map always comes out the same.</summary>
	[Property, Sync( SyncFlags.FromHost )] public int Seed { get; set; }

	/// <summary>Where it began.</summary>
	[Property, Sync( SyncFlags.FromHost )] public Vector3 Origin { get; set; }

	/// <summary>Whether it's done growing, so that it's there at once for whoever joins later.</summary>
	[Property, Sync( SyncFlags.FromHost )] public bool Grown { get; set; }

	/// <summary>A block of the map's worth of it.</summary>
	sealed class Piece
	{
		public SceneObject Object;

		/// <summary>What it's drawn with until it's all there, if that isn't what it's made of.</summary>
		public Material Fading;
		public SceneLight Light;
		public Color LightColor;
		public BBox Bounds;
		public bool Fine, Faded;
		public float Away, Reach, Shown = -1;
	}

	readonly List<Piece> pieces = new();
	SoundSource sounds;
	bool begun, ready;
	int run;
	TimeUntil seenThrough;
	float since, reach;

	/// <summary>How it went, for looking into: pieces, triangles, and how long it took.</summary>
	internal string Report { get; private set; }

	internal bool Ready => ready;

	protected override void OnStart()
	{
		if ( Networking.IsHost && !IsProxy )
			Settle();
		ShowSeed();
	}

	/// <summary>Picks how it's to grow, and does away with any that's here already.</summary>
	void Settle()
	{
		seenThrough = GrowTime + FadeTime + 8;
		var at = WorldPosition + WorldRotation.Up * 12;
		// A copy of one that's somewhere else is a new one
		if ( Seed == 0 || at.Distance( Origin ) > Space.Metre )
		{
			Seed = Game.Random.Int( 1, int.MaxValue - 1 );
			Origin = at;
			Grown = false;
		}
		foreach ( var other in Scene.GetAllComponents<TyphonCoral>().Where( x => x != this ).ToArray() )
			other.GameObject.Destroy();
	}

	async void ShowSeed()
	{
		var renderer = GetComponent<ModelRenderer>();
		if ( !renderer.IsValid() || Application.IsHeadless )
			return;
		if ( PreyGameMount.Current is { } host )
			await GameTask.RunInThreadAsync( () => CoralMaterial.Prepare( host ) );
		await GameTask.MainThread();
		var model = await Model.LoadAsync( PreyGameMount.CoralSeedUri );
		if ( renderer.IsValid() )
			renderer.Model = model;
	}

	protected override void OnDisabled() => Clear();

	void Clear()
	{
		foreach ( var piece in pieces )
		{
			piece.Object?.Delete();
			piece.Light?.Delete();
		}
		pieces.Clear();
		sounds?.Stop();
		sounds = null;
		begun = ready = false;
		run++;
		since = 0;
	}

	async Task Make()
	{
		try
		{
			await Grow();
		}
		catch ( TaskCanceledException )
		{
			// It's gone
		}
		catch ( Exception e )
		{
			Log.Warning( $"Prey: the coral didn't take: {e.Message}" );
		}
	}

	async Task Grow()
	{
		if ( PreyGameMount.Current is not { } host )
			return;
		int mine = run;
		// Whoever takes longer to get there than it does to grow still sees it grow
		bool late = Grown;
		var whole = FastTimer.StartNew();
		// Someone who's joining may not have the map yet
		for ( int i = 0; i < 300 && Scene.GetAllComponents<MapInstance>().Any( x => !x.IsLoaded && !string.IsNullOrEmpty( x.MapName ) ); i++ )
		{
			await Task.DelaySeconds( 0.1f );
			if ( !Wanted( mine ) )
				return;
		}

		if ( !late )
			PlaySound( host );
		await GameTask.RunInThreadAsync( () => CoralMaterial.Prepare( host ) );
		await GameTask.MainThread();
		var sheets = await Material.LoadAsync( PreyGameMount.CoralUri( "sheets" ) );
		var flesh = await Material.LoadAsync( PreyGameMount.CoralUri( "flesh" ) );
		var fading = await Material.LoadAsync( PreyGameMount.CoralUri( "fading" ) );

		if ( !Wanted( mine ) )
			return;
		var plan = new CoralPlan( Scene, Origin, Seed );
		var frame = FastTimer.StartNew();
		double work = 0, longest = 0;
		foreach ( var _ in plan.Work() )
		{
			double spent = frame.ElapsedMilliSeconds;
			if ( spent < Share )
				continue;
			work += spent;
			longest = Math.Max( longest, spent );
			await Task.Frame();
			if ( !Wanted( mine ) )
				return;
			frame = FastTimer.StartNew();
		}

		var chunks = await GameTask.RunInThreadAsync( plan.Build );
		await GameTask.MainThread();
		var center = Origin;
		foreach ( var part in chunks.Chunk( 4 ) )
		{
			await Task.Frame();
			if ( !Wanted( mine ) )
				return;
			foreach ( var chunk in part )
			{
				if ( !chunk.Sheets.Empty )
					pieces.Add( Place( chunk, chunk.Sheets, sheets, null, center ) );
				if ( !chunk.Flesh.Empty )
					pieces.Add( Place( chunk, chunk.Flesh, flesh, fading, center ) );
			}
		}
		foreach ( var knot in plan.Knots.OrderBy( x => x.Position.Distance( center ) ).Take( MostLights ) )
			pieces.Add( Lit( knot, center ) );

		reach = pieces.Count == 0 ? 1 : MathF.Max( pieces.Max( x => x.Away ), 1 );
		Report = $"cell {plan.Cell / Space.Metre:0.0} m, {plan.Traces} traces in {work:0} ms (longest {longest:0.0}), {plan.Shape}, {plan.Knots.Count} large, {pieces.Count} pieces, {chunks.Sum( x => x.Sheets.Triangles + x.Flesh.Triangles )} triangles, {chunks.Where( x => x.Fine ).Sum( x => x.Sheets.Triangles + x.Flesh.Triangles )} of them fine, {whole.ElapsedMilliSeconds:0} ms in all";
		since = late ? GrowTime : 0;
		ready = true;
	}

	/// <summary>Whether this is still the time it is to grow.</summary>
	bool Wanted( int mine ) => IsValid && Active && run == mine;

	Piece Place( CoralMesh.Chunk chunk, CoralMesh mesh, Material material, Material fading, Vector3 center )
	{
		// It's drawn in the order of how far things are, so it has to be where it is
		var bounds = mesh.Bounds;
		mesh.Move( -bounds.Center );
		var thing = new SceneObject( Scene.SceneWorld, Model.Builder.AddMesh( mesh.Create( material ) ).Create(), new Transform( bounds.Center ) ) { RenderingEnabled = false, Batchable = false };
		thing.Flags.CastShadows = false;
		thing.Tags.Add( "prey_coral" );
		return new Piece
		{
			Object = thing, Fading = fading, Bounds = bounds, Fine = chunk.Fine, Away = bounds.ClosestPoint( center ).Distance( center ),
			Reach = Math.Clamp( chunk.Span * 8, 32 * Space.Metre, 280 * Space.Metre ),
		};
	}

	Piece Lit( CoralKnot knot, Vector3 center )
	{
		var color = new Color( 1, 0.62f, 0.25f ) * 1.6f;
		var light = new ScenePointLight( Scene.SceneWorld, knot.Position, Math.Clamp( knot.Span * 1.4f, 5 * Space.Metre, 18 * Space.Metre ), Color.Black ) { ShadowsEnabled = false, RenderingEnabled = false };
		return new Piece { Light = light, LightColor = color, Bounds = BBox.FromPositionAndSize( knot.Position, 1 ), Away = knot.Position.Distance( center ) };
	}

	async void PlaySound( PreyGameMount host )
	{
		var shelf = await host.GetSounds();
		if ( shelf is null || !IsValid || !Active )
			return;
		sounds = new SoundSource( shelf ) { Position = Origin };
		sounds.Play( "Play_Weaver_Create_Coral" );
	}

	protected override void OnUpdate()
	{
		if ( Seed != 0 && !begun && !Application.IsHeadless )
		{
			begun = true;
			_ = Make();
		}
		// Nobody watches it here, but others do
		if ( Application.IsHeadless && Seed != 0 && Networking.IsHost && seenThrough )
			Grown = true;

		if ( sounds is not null )
		{
			sounds.Update();
			if ( !sounds.Active )
				sounds = null;
		}
		if ( ready )
			Show();
	}

	void Show()
	{
		since += Time.Delta;
		if ( since > GrowTime + FadeTime && !Grown && Networking.IsHost )
			Grown = true;

		var eye = Scene.Camera.IsValid() ? Scene.Camera.WorldPosition : Origin;
		foreach ( var piece in pieces )
		{
			float shown = Math.Clamp( (since - piece.Away / reach * GrowTime) / FadeTime, 0, 1 );
			if ( piece.Fine && shown > 0 )
				shown *= 1 - Math.Clamp( (piece.Bounds.ClosestPoint( eye ).Distance( eye ) / piece.Reach - 0.7f) / 0.3f, 0, 1 );
			if ( MathF.Abs( shown - piece.Shown ) < 0.004f && (shown is not (0 or 1) || shown == piece.Shown) )
				continue;
			piece.Shown = shown;
			if ( piece.Light is { } light )
			{
				light.LightColor = piece.LightColor * shown;
				light.RenderingEnabled = shown > 0;
			}
			else
			{
				// What's all there is solid
				if ( piece.Fading is not null && shown < 1 != piece.Faded )
				{
					piece.Faded = shown < 1;
					if ( piece.Faded )
						piece.Object.SetMaterialOverride( piece.Fading );
					else
						piece.Object.ClearMaterialOverride();
				}
				piece.Object.ColorTint = Color.White.WithAlpha( shown );
				piece.Object.RenderingEnabled = shown > 0;
			}
		}
	}
}

/// <summary>Coral to spawn.</summary>
internal sealed class CoralPrefab : ResourceLoader<PreyGameMount>
{
	public CoralPrefab() => Tags.Add( "item" );

	protected override object Load()
	{
		var builder = new PrefabBuilder()
			.WithName( Path )
			.WithMetadata( "Title", "Typhon Coral" )
			.WithMetadata( "Group", "Typhon Coral" )
			.WithMetadata( "PreviewModel", PreyGameMount.CoralSeedUri );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			// Other mods' scene systems may have put something of their own in here first, which would become the prefab
			foreach ( var stray in Game.ActiveScene.Children.ToArray() )
				stray.DestroyImmediate();

			var root = new GameObject( false, "Typhon Coral" ) { NetworkMode = NetworkMode.Object };
			root.Tags.Add( "removable", "prey_coral" );
			root.AddComponent<ModelRenderer>().RenderType = ModelRenderer.ShadowRenderType.Off;
			var ball = root.AddComponent<SphereCollider>();
			ball.Center = Vector3.Up * CoralSeedModel.Radius;
			ball.Radius = CoralSeedModel.Radius;
			root.AddComponent<TyphonCoral>();
			root.Enabled = true;
		}

		return builder.Create();
	}
}
