using Sandbox.Rendering;

namespace Doom;

public sealed partial class EpisodeEnding : Component
{
	[Property] public bool Secret { get; set; }
	[Property] public string Destination { get; set; }
	[Property] public string ArtworkDirectory { get; set; }
	[Property] public bool Scroll { get; set; }
	[Property] public SoundEvent TitleSound { get; set; }
	[Property] public string Music { get; set; }
	private enum Stage { Waiting, Story, Revealed, Artwork, Dismissed }
	private Stage stage;
	[Property] public string PicturePath { get; set; }
	private Texture picture;
	[Sync( SyncFlags.FromHost )] public bool Started { get; private set; }
	[Sync( SyncFlags.FromHost )] private TimeSince age { get; set; }
	private Texture panorama, title;
	private int titleFrame = -1;

	internal static bool Exit( Component trigger, string destination, bool secret = false )
	{
		if ( !Networking.IsHost || CampaignTravel.MapRoot( trigger ) is not { } map ) return false;
		if ( map.GetComponent<CampaignTravel>().IsValid() ) return true;
		var endings = map.GetComponentsInChildren<EpisodeEnding>();
		if ( endings.Any( e => e.Started ) ) return true;
		var ending = endings.FirstOrDefault( e => e.Secret == secret && e.Destination == destination );
		if ( ending is null )
		{
			if ( string.IsNullOrEmpty( destination ) ) return false;
			CampaignTravel.Begin( map, destination );
			return true;
		}
		ending.age = 0;
		ending.Started = true;
		return true;
	}

	protected override void OnUpdate()
	{
		if ( !Started || stage == Stage.Dismissed || Application.IsHeadless || !Scene.Camera.IsValid() ) return;
		if ( stage == Stage.Waiting )
		{
			stage = string.IsNullOrWhiteSpace( Story ) ? Stage.Artwork : Stage.Story;
			stageAge = 0;
			GetComponentInParent<MapMusic>()?.Play( stage == Stage.Artwork ? Music : StoryMusic );
		}

		using var painter = Scene.Camera.BeginOverlay();
		if ( stage is Stage.Story or Stage.Revealed )
		{
			DrawStory( painter );
			return;
		}
		if ( Destination is not null ) return;
		picture ??= Texture.Load( PicturePath, false );
		if ( picture is not { IsError: false, Height: > 0 } ) return;
		if ( Input.Pressed( "use" ) ) { stage = Stage.Dismissed; return; }
		var bounds = painter.Bounds;
		float scale = System.MathF.Min( bounds.Height / (picture.Height * 1.2f), bounds.Width / 320f );
		var size = new Vector2( picture.Width, picture.Height * 1.2f ) * scale;
		painter.Fill = Color.Black;
		painter.Rect( bounds );
		var origin = bounds.Center - size / 2;
		if ( Scroll )
		{
			int tic = (int)((string.IsNullOrWhiteSpace( Story ) ? age : stageAge) * 35);
			panorama ??= LoadSibling( "pfub2" );
			if ( panorama is { IsError: false } )
			{
				float shift = System.Math.Clamp( (tic - 230) / 2, 0, 320 ) / 320f;
				origin.x += shift * (picture.Width + panorama.Width) * 0.5f * scale;
				var otherSize = new Vector2( panorama.Width, panorama.Height * 1.2f ) * scale;
				painter.Texture( panorama, new Rect( origin - Vector2.Right * otherSize.x, otherSize ), Color.White, FilterMode.Point );
			}
			painter.Texture( picture, new Rect( origin, size ), Color.White, FilterMode.Point );
			if ( tic < 1130 ) return;
			int frame = System.Math.Clamp( (tic - 1180) / 5, 0, 6 );
			if ( frame != titleFrame )
			{
				if ( frame > 0 ) MapAudio.PlayAtListener( TitleSound );
				title = LoadSibling( $"end{frame}" );
				titleFrame = frame;
			}
			if ( title is { IsError: false } )
			{
				var titleSize = new Vector2( title.Width, title.Height * 1.2f ) * scale;
				painter.Texture( title, new Rect( bounds.Center - new Vector2( 52, 32 * 1.2f ) * scale, titleSize ), Color.White, FilterMode.Point );
			}
			return;
		}
		painter.Texture( picture, new Rect( origin, size ), Color.White, FilterMode.Point );
		if ( Cast is { Length: > 0 } ) DrawCast( painter, new Vector2( bounds.Center.x - 160 * scale, origin.y ), scale );
	}

	[Rpc.Host]
	private void ContinueCampaign()
	{
		if ( !Started || stage == Stage.Dismissed || Destination is null || CampaignTravel.MapRoot( this ) is not { } map ) return;
		stage = Stage.Dismissed;
		CampaignTravel.Begin( map, Destination );
	}

	private Texture LoadSibling( string name ) => Texture.Load( $"{ArtworkDirectory}/{name}.vtex", false );
}

[Hide]
public sealed class CampaignTravel : Component
{
	internal static GameObject MapRoot( Component trigger )
	{
		if ( trigger.GetComponentInParent<MapInstance>() is { } instance )
			return instance.IsLoaded && instance.UseMapFromLaunch ? instance.GameObject : null;

		if ( trigger.Scene.Source is not SceneFile { ResourcePath: { } path } source
			|| !path.StartsWith( "mount://doom/", System.StringComparison.OrdinalIgnoreCase )
			|| !path.Equals( LaunchArguments.Map, System.StringComparison.OrdinalIgnoreCase ) ) return null;

		var root = trigger.GameObject.Root;
		return source.GameObjects.Any( node => node.GetPropertyValue( "__guid", System.Guid.Empty ) == root.Id ) ? root : null;
	}

	internal static void Begin( GameObject map, string destination )
	{
		// Clients reconnect asynchronously. Accept only the first exit from the outgoing map.
		if ( map.GetComponent<CampaignTravel>().IsValid() ) return;
		map.AddComponent<CampaignTravel>();
		LaunchArguments.Map = destination;
		Game.Load( Game.Ident, keepClients: true );
	}
}
