using System;

namespace Descent;

// POWERUP.C do_powerup_frame. Hostages also use CT_POWERUP. The starting
// phase is serialized per level object, while the clip table belongs to the PIG.
internal struct MineClip
{
	internal int Frame, Remaining;
	int _ticks;
	MineClock _remoteClock;
	internal int Elapsed( int levelTicks, float seconds )
	{
		if ( levelTicks < 0 ) return _remoteClock.Advance( seconds ) * MineClock.Frame;
		int previous = _ticks;
		_ticks = levelTicks;
		return Math.Max( 0, levelTicks - previous ) * MineClock.Frame;
	}
	internal void Advance( int delta, int interval, int count )
	{
		Remaining -= delta;
		if ( Remaining >= 0 || interval <= 0 || count <= 0 ) return;
		int steps = 1 + (-1 - Remaining) / interval;
		Remaining += steps * interval;
		Frame = (Frame + 1 >= count ? steps - 1 : Frame + steps) % count;
	}
}

public sealed class DescentHostage : Component
{
	[Property] public int ObjectIndex { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public int Clip { get; set; }
	[Property] public int InitialFrame { get; set; }
	[Property] public int InitialTime { get; set; }
	internal DescentLevel Level;
	internal bool Rescued;
	SpriteRenderer _sprite;
	MineClip _phase;
	Vector3 _up;

	protected override void OnStart()
	{
		if ( Application.IsHeadless || GameMount.Current?.Pig is not { } pig ) return;
		_up = WorldRotation.Up;
		_phase = new() { Frame = InitialFrame, Remaining = InitialTime };
		_sprite = DescentClip.CreateSprite( GameObject, Clip, Radius );
		if ( !_sprite.IsValid() ) return;
		_sprite.Sprite = GameMount.Current.Frame( pig.ClipFrame( Clip, InitialFrame ).Bitmap );
		_sprite.Billboard = SpriteRenderer.BillboardMode.None;
	}

	protected override void OnUpdate()
	{
		if ( !_sprite.IsValid() || GameMount.Current?.Pig is not { } pig ) return;
		int old = _phase.Frame;
		int delta = _phase.Elapsed( Level.IsValid() ? Level.SimulationTicks : -1, Time.Delta );
		_phase.Advance( delta, (int)(pig.ClipFrameTime( Clip ) * 65536), pig.ClipFrame( Clip, 0 ).Count );
		if ( _phase.Frame != old ) _sprite.Sprite = GameMount.Current.Frame( pig.ClipFrame( Clip, _phase.Frame ).Bitmap );
		// OBJECT.C draw_object_tmap_rod preserves the authored up axis even in a rolled tunnel.
		if ( Scene.Camera is not { } camera ) return;
		var toEye = camera.WorldPosition - WorldPosition;
		var across = toEye - _up * toEye.Dot( _up );
		if ( across.LengthSquared > 0 ) WorldRotation = Rotation.LookAt( across, _up );
	}
}

public sealed partial class DescentLevel
{
	public int HostagesOnBoard { get; private set; }
	public int HostagesTotal { get; private set; }
	public int MapScore { get; private set; }

	void SpawnItem( RetailMine.Placement obj )
	{
		bool hostage = obj.Type == 3;
		if ( hostage ) HostagesTotal++;
		if ( !Networking.IsHost ) return;
		var item = new GameObject( false, (hostage ? "Hostage " : "Powerup ") + obj.Index )
		{
			WorldPosition = WorldTransform.PointToWorld( obj.Position.Position ),
			NetworkMode = NetworkMode.Object
		};
		_actors.Add( item );
		item.Tags.Add( "trigger" );
		var appearance = obj.Appearance.Span;
		int frame = appearance[8], remaining = BitConverter.ToInt32( appearance[4..] );
		if ( hostage )
		{
			item.WorldRotation = WorldRotation * Rotation.LookAt( obj.Forward.Direction, obj.Up.Direction );
			var person = item.AddComponent<DescentHostage>();
			person.Level = this;
			person.ObjectIndex = obj.Index;
			person.Radius = obj.Size / 65536f * PolyModelLoader.UnitScale;
			person.Clip = BitConverter.ToInt32( appearance );
			person.InitialFrame = frame;
			person.InitialTime = remaining;
		}
		else
		{
			var pickup = item.AddComponent<PyroPickup>();
			pickup.Kind = obj.Id;
			pickup.Level = this;
			pickup.LightSegment = obj.Segment;
			pickup.ObjectIndex = obj.Index;
			pickup.InitialFrame = frame;
			pickup.InitialTime = remaining;
		}
		item.Enabled = true;
		if ( Networking.IsActive ) item.NetworkSpawn();
	}

	internal void Rescue( DescentHostage hostage, PyroGX ship )
	{
		if ( !Networking.IsHost || hostage.Rescued || hostage.Level != this ) return;
		hostage.Rescued = true;
		HostagesOnBoard++;
		ship.PlayerRescues++;
		Award( 1000, ship );
		DescentEffects.PlayGameSound( 91, hostage.WorldPosition );
		hostage.GameObject.Destroy();
	}
}
