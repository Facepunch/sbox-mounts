using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class XenPlantLight : MapEntity, Component.ITriggerListener
{
	enum Pose { Idle, Retract, Hidden, Stand }
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public Color GlowColor { get; set; }
	[Property] public float RetractDuration { get; set; }
	[Property] public float StandDuration { get; set; }
	[Property] public BoxCollider Volume { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( PoseChanged ) )] Pose State { get; set; }
	TimeUntil _animationEnds, _returnTime;
	SpriteRenderer _glow;

	internal static XenPlantLight Create( HalfLifeMount mount, Entity entity )
	{
		if ( mount.FindMountPath( "models/light.mdl" ) is not { } file ) return null;
		var path = $"mount://{mount.Ident}/{file}.vmdl";
		if ( Model.Load( path ) is not { IsError: false } model || mount.GetByPath( path ) is not ModelLoader loader ) return null;
		if ( loader.Sequences.FirstOrDefault( seq => seq.Name == "retract" ) is not { } retract ||
			loader.Sequences.FirstOrDefault( seq => seq.Name == "delpoy" ) is not { } stand ) return null;
		var go = MapBuilder.CreatePoint( entity );
		go.WorldRotation = Rotation.Identity;
		var visual = new GameObject( go, true, "Model" ) { LocalRotation = entity.Rotation };
		var renderer = visual.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		renderer.CreateAttachments = true;
		var volume = go.AddComponent<BoxCollider>();
		volume.Static = true;
		volume.IsTrigger = true;
		volume.Center = Vector3.Up * 16;
		volume.Scale = new Vector3( 160, 160, 32 );
		var plant = go.AddComponent<XenPlantLight>();
		plant.Renderer = renderer;
		plant.Volume = volume;
		plant.RetractDuration = retract.Duration;
		plant.StandDuration = stand.Duration;
		var color = entity.RenderColor / 255f;
		plant.GlowColor = new Color( color.x, color.y, color.z, entity.RenderAmt / 255f );
		return plant;
	}

	protected override void OnStart()
	{
		if ( !Renderer.IsValid() ) return;
		if ( !Application.IsDedicatedServer && Renderer.GetAttachmentObject( "attachment1" ) is { } attachment
			&& Sandbox.Mounting.Directory.Get( "hl1" ) is HalfLifeMount mount && mount.GetIndexedSprite( "flare3" ) is { } sprite )
		{
			var go = new GameObject( attachment, true, "Glow" ) { NetworkMode = NetworkMode.Never };
			_glow = go.AddComponent<SpriteRenderer>();
			_glow.Sprite = sprite;
			_glow.Size = sprite.Animations[0].Frames[0].Texture.Width;
			_glow.Additive = true;
			_glow.Color = GlowColor;
		}
		PoseChanged( State, State );
		if ( State == Pose.Idle && Renderer.SceneModel.IsValid() ) Renderer.Sequence.TimeNormalized = Game.Random.Float();
	}

	void PoseChanged( Pose previous, Pose current )
	{
		if ( !Renderer.IsValid() ) return;
		// "delpoy" is the sequence label in the shipped light.mdl.
		Renderer.Sequence.Name = current switch { Pose.Retract => "retract", Pose.Hidden => "hide", Pose.Stand => "delpoy", _ => "idle1" };
		Renderer.Sequence.Looping = current is Pose.Idle or Pose.Hidden;
		if ( _glow.IsValid() ) _glow.Enabled = current != Pose.Hidden;
	}

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || !other.GetComponentInParent<PlayerController>().IsValid() ) return;
		_returnTime = 5;
		if ( State is not (Pose.Idle or Pose.Stand) ) return;
		State = Pose.Retract;
		_animationEnds = RetractDuration;
	}

	void ITriggerListener.OnTriggerExit( Collider other )
	{
		if ( Networking.IsHost && other.IsValid() && other.GetComponentInParent<PlayerController>().IsValid() ) _returnTime = 5;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || State == Pose.Idle ) return;
		switch ( State )
		{
			case Pose.Retract when _animationEnds <= 0:
				State = Pose.Hidden;
				if ( Map.IsValid() ) Fire( Map.BuildOutput( Target, UseType.Off ), GameObject );
				break;
			case Pose.Hidden when _returnTime <= 0:
				if ( Volume.IsValid() && Volume.Touching.Any( c => c.IsValid() && c.GetComponentInParent<PlayerController>().IsValid() ) )
				{
					_returnTime = 5;
					break;
				}
				State = Pose.Stand;
				_animationEnds = StandDuration;
				if ( Map.IsValid() ) Fire( Map.BuildOutput( Target, UseType.On ), GameObject );
				break;
			case Pose.Stand when _animationEnds <= 0:
				State = Pose.Idle;
				break;
		}
	}
}
