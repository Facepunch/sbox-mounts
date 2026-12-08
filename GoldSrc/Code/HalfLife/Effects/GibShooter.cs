using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class GibShooter : MapEntity
{
	[Property] public string Asset { get; set; }
	[Property] public bool Human { get; set; }
	[Property] public Vector3 Direction { get; set; }
	[Property] public int Count { get; set; }
	[Property] public bool Repeatable { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float Variance { get; set; }
	[Property] public float Lifetime { get; set; }
	[Property] public float Scale { get; set; } = 1f;
	[Property] public int Skin { get; set; }
	[Property] public Color Tint { get; set; } = Color.White;
	[Property] public bool Additive { get; set; }
	[Property] public string ImpactSound { get; set; }

	int _remaining;
	TimeUntil _next;

	internal static GibShooter Create( HalfLifeMount mount, Entity entity )
	{
		var go = MapBuilder.CreatePoint( entity );
		go.NetworkMode = NetworkMode.Object;
		var effect = go.AddComponent<GibShooter>();
		effect.Human = entity.ClassName == "gibshooter";
		var path = effect.Human ? "models/hgibs.mdl" : entity.GetString( "shootmodel" )?.ToLowerInvariant();
		if ( path?.StartsWith( "sprites/" ) == true && path.EndsWith( ".spr" ) ) effect.Asset = path[8..^4];
		else if ( path is not null && mount.FindMountPath( path ) is { } mounted ) effect.Asset = $"mount://{mount.Ident}/{mounted}.vmdl";
		effect.Count = System.Math.Max( entity.GetInt( "m_iGibs" ), 1 );
		effect.Direction = entity.MoveDirection;
		effect.Speed = entity.GetFloat( "m_flVelocity" );
		effect.Variance = entity.GetFloat( "m_flVariance" );
		effect.Interval = PositiveOrDefault( entity.GetFloat( "delay" ), 0.1f );
		effect.Lifetime = PositiveOrDefault( entity.GetFloat( "m_flGibLife" ), 25 );
		effect.Repeatable = (entity.SpawnFlags & 1) != 0;
		if ( effect.Human ) return effect;
		effect.Scale = PositiveOrDefault( entity.GetFloat( "scale" ), 1 );
		effect.Skin = entity.GetInt( "skin" );
		var rgb = entity.RenderColor;
		effect.Tint = (rgb == Vector3.Zero || entity.RenderMode == 0 ? Color.White : new Color( rgb.x / 255, rgb.y / 255, rgb.z / 255 ))
			.WithAlpha( entity.RenderMode == 0 ? 1 : entity.RenderAmt / 255f );
		effect.Additive = entity.RenderMode is 3 or 5;
		effect.ImpactSound = entity.GetInt( "shootsounds", -1 ) switch
		{
			0 => "debris/glass", 1 => "debris/wood", 2 => "debris/metal", 3 => "debris/flesh", 4 => "debris/concrete", _ => null
		};
		return effect;
	}

	static float PositiveOrDefault( float value, float fallback ) => value > 0 ? value : fallback;

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );
	public override void Trigger( GameObject activator = null )
	{
		if ( !CanTrigger || !Networking.IsHost ) return;
		if ( _remaining == 0 ) _remaining = Count;
		_next = 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || _remaining == 0 || _next > 0 ) return;
		Emit( Game.Random.Int( 0, int.MaxValue - 1 ) );
		_next = Interval;
		if ( --_remaining == 0 && !Repeatable ) Kill();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Emit( int seed )
	{
		if ( Application.IsDedicatedServer || Asset is null || Sandbox.Mounting.Directory.Get( "hl1" ) is not HalfLifeMount mount ) return;
		var random = new System.Random( seed );
		var gib = Gib.Create( WorldPosition, Human ? Npc.BloodColor.Red : Npc.BloodColor.None );
		var go = gib.GameObject;
		gib.ImpactSound = ImpactSound;
		if ( Asset.StartsWith( "mount://" ) && Model.Load( Asset ) is { IsError: false } model )
		{
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = model;
			renderer.Tint = Tint;

			if ( Skin > 0 ) renderer.MaterialGroup = $"Skin {Skin}";
			if ( model.Parts.All.FirstOrDefault() is { } part && part.Choices.Count > 1 )
				renderer.SetBodyGroup( part.Name, random.Int( Human ? 1 : 0, part.Choices.Count - 1 ) );
			if ( Tint.a < 1f ) Gib.SetFadeEnabled( renderer, true );
			go.WorldScale = Vector3.One * Scale;
		}
		else if ( !Asset.StartsWith( "mount://" ) && mount.GetIndexedSprite( Asset ) is { } sprite )
		{
			var renderer = go.AddComponent<SpriteRenderer>();
			var image = sprite.Animations[0].Frames[0].Texture;
			renderer.Sprite = sprite;
			renderer.Size = new Vector2( image.Width, image.Height ) * Scale;
			renderer.Color = Tint;
			renderer.Additive = Additive;
			renderer.Lighting = false;
			renderer.Shadows = false;
		}
		else { go.Destroy(); return; }
		var collider = go.AddComponent<BoxCollider>();
		collider.Scale = Vector3.One * 2;
		var velocity = (Direction + random.VectorInCube( Variance )).Normal * Speed;
		gib.Launch( collider, velocity, Lifetime * random.Float( 0.95f, 1.05f ), random, emitted: true );
	}
}
