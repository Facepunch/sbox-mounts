namespace IdTech3.jedi;

public abstract partial class JediWeapon
{
	private static readonly Dictionary<string, Texture> InventoryIcons = new( StringComparer.OrdinalIgnoreCase );
	private static TimeUntil nextIconRender;
	private int iconRenderAttempts;

	private void UpdateInventoryIcon()
	{
		if ( Application.IsDedicatedServer || DisplayIcon is { IsError: false } ||
			Owner is not { IsValid: true, IsProxy: false } || iconRenderAttempts >= 3 )
			return;
		if ( PickupModel is not { IsError: false, ResourcePath.Length: > 0 } model )
			return;

		if ( InventoryIcons.TryGetValue( model.ResourcePath, out var cached ) )
		{
			DisplayIcon = cached;
			return;
		}
		if ( nextIconRender > 0 )
			return;
		nextIconRender = .1f;
		iconRenderAttempts++;

		try
		{
			var icon = RenderInventoryIcon( model );
			if ( icon is { IsError: false } )
				DisplayIcon = InventoryIcons[model.ResourcePath] = icon;
		}
		catch ( Exception exception )
		{
			if ( iconRenderAttempts == 3 )
				Log.Warning( $"Could not render inventory icon for {model.ResourcePath}: {exception.Message}" );
		}
	}

	private static Texture RenderInventoryIcon( Model model )
	{
		const int width = 256, height = 128;
		using var bitmap = new Bitmap( width, height );
		bitmap.Clear( Color.Transparent );

		var scene = Scene.CreateEditorScene();
		try
		{
			using var scope = scene.Push();
			var cameraObject = new GameObject( true, "Weapon icon camera" );
			var camera = cameraObject.AddComponent<CameraComponent>();
			camera.IsMainCamera = true;
			camera.Orthographic = true;
			camera.BackgroundColor = Color.Transparent;
			camera.ZNear = 1;
			cameraObject.AddComponent<Highlight>();

			var bounds = model.RenderBounds;
			var size = bounds.Size;
			var rotation = size.z > Math.Max( size.x, size.y ) ? Rotation.FromRoll( 90 )
				: size.x >= size.y ? Rotation.FromYaw( 90 ) : Rotation.Identity;
			var modelObject = new GameObject( true, "Weapon icon model" );
			modelObject.WorldRotation = rotation;
			modelObject.WorldPosition = -(rotation * bounds.Center);
			var renderer = modelObject.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = false;
			renderer.PlaybackRate = 0;
			renderer.MaterialOverride = Material.Load( "materials/default/hud_icon.vmat" );

			var outline = modelObject.AddComponent<HighlightOutline>();
			outline.Color = Color.White;
			outline.ObscuredColor = Color.Transparent;
			outline.Width = 1.5f;

			var extents = Vector3.Max( (rotation * new Vector3( size.x, 0, 0 )).Abs(),
				Vector3.Max( (rotation * new Vector3( 0, size.y, 0 )).Abs(), (rotation * new Vector3( 0, 0, size.z )).Abs() ) );
			camera.OrthographicHeight = Math.Max( 1, Math.Max( extents.z, extents.y * height / width ) * 1.1f );
			camera.WorldPosition = Vector3.Backward * (extents.x + 64);
			camera.WorldRotation = Rotation.Identity;
			camera.ZFar = extents.x * 2 + 128;
			scene.EditorTick( RealTime.Now, RealTime.Delta );
			camera.RenderToBitmap( bitmap, renderUI: false );
			return bitmap.GetPixels().Any( pixel => pixel.a > 0 ) ? bitmap.ToTexture( false ) : null;
		}
		finally
		{
			scene.Destroy();
		}
	}
}