namespace Marathon;

/// <summary>
/// A gun's icon for the toolbar and the kill feed. Marathon only has silhouettes for 13 kinds of gun, so it is made the
/// way the sandbox made those of its own weapons: the model from the side in its icon material, with an outline. White on
/// transparent; the toolbar colours it. It starts out empty and <see cref="WeaponIcons"/> draws it, because a mounted
/// texture has a path, which is what goes to other players and into saved games.
/// </summary>
internal sealed class WeaponIconLoader( string prefab ) : ResourceLoader<MarathonMount>
{
	internal const string Material = "materials/default/hud_icon.vmat";
	const int Width = 320, Height = 160;

	/// <summary>Where a gear model's icon is.</summary>
	internal static string PathOf( string model ) => $"weapons/icons/{model}";

	protected override object Load()
	{
		if ( !FileSystem.Mounted.FileExists( Material + "_c" ) ) return null; // not in the sandbox
		var texture = Texture.Create( Width, Height, ImageFormat.RGBA8888 ).WithName( Path ).WithData( new byte[Width * Height * 4] ).Finish(); // named, or it has no path
		if ( !Application.IsHeadless ) WeaponIcons.Add( prefab, texture );
		return texture;
	}
}

/// <summary>
/// Gives the guns people carry their icons, and draws those, one a frame. Not left to the guns: one that is carried but not
/// held is switched off, and nothing of it runs.
/// </summary>
public sealed class WeaponIcons : GameObjectSystem<WeaponIcons>
{
	/// <summary>Drawn at the size of the sandbox's own, whose hatching is in pixels.</summary>
	const int DrawWidth = 512, DrawHeight = 256;
	const float Wait = 0.4f;
	const int MostTries = 8;

	sealed class Job
	{
		public string Prefab;
		public Texture Texture;
		public int Tries, Filled = -1;
		public RealTimeUntil Next;
	}

	static readonly List<Job> _jobs = new();
	readonly HashSet<Guid> _asked = new();

	public WeaponIcons( Scene scene ) : base( scene ) => Listen( Stage.FinishUpdate, 0, Update, "MarathonWeaponIcons" );

	internal static void Add( string prefab, Texture texture )
	{
		lock ( _jobs ) _jobs.Add( new Job { Prefab = prefab, Texture = texture } );
	}

	void Update()
	{
		if ( Scene.IsEditor ) return; // also the scene an icon is drawn in
		foreach ( var inventory in Scene.GetAllComponents<BaseInventoryComponent>() )
			foreach ( var item in inventory.Items )
				if ( item is MarathonWeapon { DisplayIcon: null } gun && _asked.Add( gun.Id ) )
					gun.DisplayIcon = Texture.Load( $"mount://marathon/{WeaponIconLoader.PathOf( gun.GearModel )}.vtex", false );

		Job job;
		lock ( _jobs ) job = _jobs.FirstOrDefault( j => j.Next );
		if ( job is null ) return;

		bool done = true;
		try
		{
			// A model that was only just loaded can still lack its body: drawn until two pictures in a row are the same.
			var prefab = job.Texture.IsValid() ? ResourceLibrary.Get<PrefabFile>( job.Prefab ) : null;
			if ( job.Texture.IsValid() && prefab is null )
			{
				if ( job.Tries == 0 ) _ = ResourceLibrary.LoadAsync<PrefabFile>( job.Prefab );
				done = ++job.Tries >= MostTries * 4;
				job.Next = Wait;
			}
			else if ( prefab is not null && Draw( prefab ) is { } picture )
			{
				int filled = picture.GetPixels().Count( p => p.a > 0.5f );
				done = filled > 0 && filled == job.Filled || ++job.Tries >= MostTries;
				if ( filled != job.Filled )
				{
					using var small = picture.Resize( job.Texture.Width, job.Texture.Height );
					job.Texture.Update( small.GetPixels32() );
				}
				job.Filled = filled;
				job.Next = Wait;
				picture.Dispose();
			}
		}
		catch ( Exception e ) { Log.Warning( $"Marathon: icon of {job.Prefab}: {e.Message}" ); }
		if ( done ) lock ( _jobs ) _jobs.Remove( job );
	}

	static Bitmap Draw( PrefabFile prefab )
	{
		var material = Material.Load( WeaponIconLoader.Material );
		var scene = Scene.CreateEditorScene();
		try
		{
			using var scope = scene.Push();
			var gun = GameObject.Clone( prefab, new CloneConfig { Transform = new Transform( Vector3.Zero, Rotation.FromYaw( 90 ) ), StartEnabled = true } );
			var renderers = gun.GetComponentsInChildren<ModelRenderer>().ToArray();
			foreach ( var r in renderers ) r.MaterialOverride = material;
			var outline = gun.Components.Create<HighlightOutline>();
			outline.Color = Color.White;
			outline.ObscuredColor = Color.Transparent;
			outline.Width = 1.5f;

			var camera = new GameObject( true, "camera" ).Components.Create<CameraComponent>();
			camera.Components.Create<Highlight>();
			camera.BackgroundColor = Color.Transparent;
			camera.Orthographic = true;
			camera.ZNear = 1;
			scene.EditorTick( 0, 0 );

			var bounds = BBox.FromBoxes( renderers.Select( r => r.Bounds ) );
			camera.OrthographicHeight = MathF.Max( bounds.Size.z, bounds.Size.y * DrawHeight / DrawWidth ) * 1.1f;
			camera.WorldPosition = bounds.Center.WithX( bounds.Mins.x - 64 );
			camera.ZFar = bounds.Size.x + 128;
			var picture = new Bitmap( DrawWidth, DrawHeight );
			camera.RenderToBitmap( picture, false );
			return picture;
		}
		finally { scene.Destroy(); }
	}
}
