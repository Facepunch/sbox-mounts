using System;
using Sandbox.UI;

namespace Source1.JabroniBrawl;

[Hide]
public sealed class RadarDisplay : Component
{
	const float Size = 176;
	RadarPanel _panel;

	internal static void Ensure( Scene scene )
	{
		if ( scene.GetAllComponents<RadarDisplay>().Any() ) return;
		var go = new GameObject( scene, true, "Jabroni radar display" ) { NetworkMode = NetworkMode.Never };
		go.AddComponent<ScreenPanel>();
		go.AddComponent<RadarDisplay>();
	}

	protected override void OnStart()
	{
		_panel = new RadarPanel { Parent = GetComponent<ScreenPanel>().GetPanel() };
		_panel.Style.Position = PositionMode.Absolute;
		_panel.Style.Width = _panel.Style.Height = Size;
		_panel.Style.Top = _panel.Style.Right = 24;
		_panel.Style.PointerEvents = PointerEvents.None;
	}

	protected override void OnUpdate()
	{
		var sensor = Scene.GetAllComponents<RadarSensor>()
			.Where( x => x.Deployed && x.Attacker?.GetComponent<PlayerController>() is { IsProxy: false, UseCameraControls: true } )
			.OrderBy( x => x.WorldPosition.DistanceSquared( x.Attacker.WorldPosition ) )
			.FirstOrDefault();

		if ( !sensor.IsValid() )
		{
			GameObject.Destroy();
			return;
		}

		_panel.Sensor = sensor;
	}

	sealed class RadarPanel : Panel
	{
		internal RadarSensor Sensor { get; set; }

		public override void OnDraw( Painter painter )
		{
			if ( !Sensor.IsValid() ) return;
			var center = new Vector2( Size * 0.5f );
			painter.Fill = new Color( 0.03f, 0.08f, 0.07f, 0.85f );
			painter.Stroke = new Stroke( Color.White.WithAlpha( 0.25f ), 1 );
			painter.Circle( center, Size * 0.5f - 2 );

			var viewer = Sensor.Attacker?.GetComponent<PlayerController>();
			if ( !viewer.IsValid() ) return;
			var view = Rotation.FromYaw( viewer.EyeAngles.yaw );
			Vector2 Project( Vector3 offset ) => center + new Vector2( offset.Dot( view.Right ), -offset.Dot( view.Forward ) )
				* ((Size * 0.5f - 4) / RadarSensor.ScanRange);

			if ( Sensor.Outline is { Length: RadarSensor.Samples } outline )
			{
				Span<Vector2> points = stackalloc Vector2[RadarSensor.Samples];
				for ( var i = 0; i < points.Length; i++ ) points[i] = Project( outline[i] );
				painter.Fill = new Color( 0.16f, 0.28f, 0.24f, 0.5f );
				painter.Stroke = new Stroke( new Color( 0.52f, 0.81f, 0.63f, 0.55f ), 1 );
				painter.Polygon( points );
			}

			var self = viewer.WorldPosition - Sensor.WorldPosition;
			painter.Stroke = Stroke.None;
			painter.Fill = Color.White;
			if ( self.WithZ( 0 ).LengthSquared < RadarSensor.ScanRange * RadarSensor.ScanRange )
				painter.Circle( Project( self ), 3 );

			if ( Sensor.Jammed )
			{
				painter.TextStyle = new TextStyle { Color = Color.White, FontSize = 14, Alignment = TextFlag.Center };
				painter.Text( "Jammed", new Rect( 0, 0, Size, Size ) );
				return;
			}

			painter.Fill = new Color( 1, 0.66f, 0.23f, 0.62f );
			foreach ( var point in Sensor.HiddenContacts ?? [] ) painter.Circle( Project( point ), 2.5f );
			painter.Fill = new Color( 1, 0.66f, 0.23f );
			foreach ( var point in Sensor.Contacts ?? [] ) painter.Circle( Project( point ), 3.5f );
		}
	}
}
