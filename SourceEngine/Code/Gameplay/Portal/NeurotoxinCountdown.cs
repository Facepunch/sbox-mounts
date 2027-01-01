using System;

namespace Source1.Portals;

[Hide]
public sealed class NeurotoxinCountdown : Component, IMapInput
{
	[Property] public float Width { get; set; }
	[Property] public float Height { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Visible { get; private set; }
	[Sync( SyncFlags.FromHost )] public TimeUntil Deadline { get; set; }

	TextRenderer _text;
	int _last = -1;

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"enable" => this.Call( nameof( Show ) ),
		"disable" => this.Call( nameof( Hide ) ),
		_ => null
	};

	public void Show() => Visible = true;
	public void Hide() => Visible = false;

	protected override void OnFixedUpdate()
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || Width <= 0 || Height <= 0 ) return;
		var ticks = (int)(Deadline.Relative.Clamp( 0, 5999.99f ) * 100);
		if ( !Visible || Deadline.Absolute == 0 || (ticks == 0 && (int)(Time.Now * 10) % 2 != 0) )
		{
			if ( _text.IsValid() ) _text.Enabled = false;
			return;
		}

		if ( !_text.IsValid() )
		{
			// Source screens start at the lower left, with +X facing the viewer.
			var panel = new GameObject( GameObject, false, "Countdown" )
			{
				NetworkMode = NetworkMode.Never,
				LocalPosition = Vector3.Left * (Width * 0.5f) + Vector3.Up * (Height * 0.5f),
				LocalRotation = Rotation.FromYaw( 180 )
			};
			_text = panel.AddComponent<TextRenderer>();
			_text.Scale = MathF.Min( Width / 5, Height ) / 64;
			_last = -1;
			panel.Enabled = true;
		}
		_text.Enabled = true;
		if ( ticks == _last ) return;
		_last = ticks;
		var value = $"{ticks / 6000:00}:{ticks / 100 % 60:00}:{ticks % 100:00}";
		_text.TextScope = new( value, new Color( 1, 0.3f, 0.1f ), 64, "Roboto Mono", 700 );
	}
}
