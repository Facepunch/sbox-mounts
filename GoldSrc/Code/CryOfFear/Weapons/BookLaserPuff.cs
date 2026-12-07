using System;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed class BookLaserPuff : Component
{
	Vector3 _origin, _velocity;
	SpriteRenderer _smoke, _flame;
	float _angle, _spin;
	TimeSince _age;

	internal static void Emit( GameMount mount, Vector3 origin, Vector3 direction )
	{
		if ( mount?.GetIndexedSprite( "blacksmoke" ) is not { } smoke ||
			mount.GetIndexedSprite( "cexplo" ) is not { } flame ) return;

		var go = new GameObject( false, "Book Laser flame" )
		{
			NetworkMode = NetworkMode.Never,
			WorldPosition = origin
		};
		var puff = go.AddComponent<BookLaserPuff>();
		puff._origin = origin;
		puff._velocity = direction * 600 + Rotation.FromYaw( 45 ).Forward * 30;
		puff._angle = Game.Random.Float( 0, 360 );
		puff._spin = Game.Random.Float( -40, 40 );
		puff._age = 0;
		puff._smoke = AddLayer( go, smoke, false );
		puff._flame = AddLayer( go, flame, true );
		go.Enabled = true;
		puff.UpdateLayers();
	}

	static SpriteRenderer AddLayer( GameObject go, Sprite sprite, bool additive )
	{
		var renderer = go.AddComponent<SpriteRenderer>();
		renderer.Sprite = sprite;
		renderer.Additive = additive;
		renderer.PlaybackSpeed = 0;
		return renderer;
	}

	protected override void OnUpdate()
	{
		if ( _age >= 1 )
		{
			GameObject.Destroy();
			return;
		}
		UpdateLayers();
	}

	void UpdateLayers()
	{
		float age = _age;
		WorldPosition = _origin + _velocity * age;
		WorldRotation = Rotation.FromRoll( _angle + _spin * age );
		_smoke.Size = _flame.Size = new Vector2( 10 + 140 * age );
		_smoke.Color = Color.Black.WithAlpha( 0.25f - 0.1f * age );
		_flame.Color = Color.Lerp( new Color32( 0, 0, 255 ), new Color32( 170, 50, 0 ), age ).WithAlpha( 0.75f * (1 - age) );
		_smoke.CurrentFrameIndex = Math.Min( (int)(16 * age), 15 );
		_flame.CurrentFrameIndex = Math.Min( 4 + (int)(21 * age), 24 );
	}
}
