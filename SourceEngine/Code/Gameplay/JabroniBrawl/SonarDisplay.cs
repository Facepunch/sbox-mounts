using Sandbox.UI;

namespace Source1.JabroniBrawl;

[Hide]
public sealed class SonarDisplay : Component
{
	const string Icons = "mount://jbep3/materials/panorama/worldmarkers/fg/";
	record struct Echo( Vector3 Position, bool Player, TimeUntil Expires );

	readonly List<Echo> _echoes = [];
	GameObject _viewer;

	internal static void Mark( GameObject viewer, Vector3 position, bool player, float duration )
	{
		var display = viewer.Scene.GetAllComponents<SonarDisplay>().FirstOrDefault( x => x._viewer == viewer );
		if ( !display.IsValid() )
		{
			var go = new GameObject( viewer.Scene, false, "Jabroni Sonar contacts" ) { NetworkMode = NetworkMode.Never };
			go.AddComponent<ScreenPanel>();
			display = go.AddComponent<SonarDisplay>();
			display._viewer = viewer;
			go.Enabled = true;
		}
		display._echoes.Add( new Echo( position, player, duration ) );
	}

	protected override void OnStart()
	{
		var root = GetComponent<ScreenPanel>().GetPanel();
		var panel = new EchoPanel { Display = this, Parent = root };
		panel.Style.Width = Length.Percent( 100 );
		panel.Style.Height = Length.Percent( 100 );
		panel.Style.PointerEvents = PointerEvents.None;
	}

	protected override void OnUpdate()
	{
		_echoes.RemoveAll( echo => echo.Expires <= 0 );
		if ( !_viewer.IsValid() || _echoes.Count == 0 ) GameObject.Destroy();
	}

	sealed class EchoPanel : Panel
	{
		static readonly Color PlayerTint = new Color32( 255, 64, 64, 255 );
		Texture _person;
		Texture _question;
		internal SonarDisplay Display { get; set; }

		public override void OnDraw( Painter painter )
		{
			var camera = Display.Scene.Camera;
			if ( !camera.IsValid() || Display._viewer.GetComponentInChildren<RadioJam>() is { Jammed: true } ) return;
			_person ??= Texture.Load( Icons + "person.png.vtex" );
			_question ??= Texture.Load( Icons + "question.png.vtex" );

			var size = Box.Rect.Size;
			if ( size.x <= 0 || size.y <= 0 ) return;
			var center = size * 0.5f;
			foreach ( var echo in Display._echoes )
			{
				var normal = camera.PointToScreenNormal( echo.Position, out var behind );
				var offset = normal * size - center;
				if ( behind ) offset = -offset;
				var radial = offset / (center * 0.84f);
				if ( radial.LengthSquared > 1 ) offset /= radial.Length;
				var position = center + offset;
				var tint = echo.Player ? PlayerTint : Color.White;
				var texture = echo.Player ? _person : _question;
				if ( texture.IsValid() )
					painter.Texture( texture, new Rect( position - new Vector2( 14 ), new Vector2( 28 ) ),
						tint.WithAlpha( ((float)echo.Expires * 4).Clamp( 0, 1 ) ) );
			}
		}
	}
}
