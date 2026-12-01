using GoldSrc.HalfLife;

namespace GoldSrc.Maps;

public sealed class MonsterMaker : MapEntity
{
	[Property] public string ChildClass { get; set; }
	[Property] public string ChildName { get; set; }
	[Property] public string PrefabPath { get; set; }
	[Property] public int Count { get; set; }
	[Property] public int MaxLive { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public bool StartActive { get; set; }
	[Property] public bool HitMonsterClip { get; set; }
	[Property] public bool Cyclic { get; set; }
	[Property, Hide] public bool WaitForChildren { get; set; }
	[Property, Hide] public Dictionary<string, string> ChildProperties { get; set; }

	readonly List<GameObject> _children = [];
	bool _active, _exhausted, _fadeChildren;
	float? _ground;
	TimeUntil _next;

	internal sealed record SavedChild( Transform Transform, float? Health, Npc.SavedMagazine Magazine = null, ConditionZeroDeletedScenes.KeyValueChanger.SavedChanges CampaignChanges = null, Monster.SavedCampaign CampaignActor = null );
	internal sealed record SavedMaker( int Count, bool Active, bool Exhausted, float NextSpawn, SavedChild[] Children );

	internal SavedMaker CaptureMaker() => new( Count, _active, _exhausted, _next,
		_children.Where( IsLiveChild )
			.Select( go => new SavedChild( go.WorldTransform, go.GetComponent<Npc>()?.Health, go.GetComponent<Npc>()?.CaptureMagazine(), go.GetComponent<Monster>()?.CampaignChanges, go.GetComponent<Monster>()?.CaptureCampaign() ) ).ToArray() );

	private static bool IsLiveChild( GameObject child ) => child.IsValid() && !child.IsDestroyed && child.GetComponent<Npc>() is not { Health: <= 0 };

	internal void RestoreMaker( SavedMaker state )
	{
		foreach ( var child in _children )
			if ( child.IsValid() ) child.Destroy();
		_children.Clear();
		Count = state.Count;
		_active = state.Active;
		_exhausted = state.Exhausted;
		_next = state.NextSpawn;
		foreach ( var child in state.Children ) CreateChild( child.Transform, child );
	}

	protected override void OnStart()
	{
		_active = StartActive;
		_fadeChildren = Count != 1;
		_next = Interval;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !_active || _exhausted || _next > 0 ) return;
		_next = Interval;
		SpawnChild();
	}

	public override void Trigger( GameObject activator = null ) => UseMaker( !_active );
	public override void TurnOn( GameObject activator = null ) => UseMaker( true );
	public override void TurnOff( GameObject activator = null ) => UseMaker( false );

	private void UseMaker( bool active )
	{
		if ( !CanTrigger || !Networking.IsHost || _exhausted ) return;
		if ( Cyclic ) SpawnChild();
		else if ( _active != active )
		{
			_active = active;
			_next = 0;
		}
	}

	private void SpawnChild()
	{
		_children.RemoveAll( go => !IsLiveChild( go ) );
		if ( WaitForChildren && _children.Any( go => go.Enabled ) ) return;
		if ( MaxLive > 0 && _children.Count >= MaxLive ) return;
		var pos = WorldPosition;
		_ground ??= Scene.Trace.Ray( pos, pos + Vector3.Down * 2048 ).WithoutTags( "npc", "player", "trigger" ).Run().EndPosition.z;
		var bounds = new BBox( new Vector3( pos.x - 34, pos.y - 34, _ground.Value ), pos + new Vector3( 34, 34, 0 ) );
		if ( Scene.FindInPhysics( bounds ).Any( go => go.GetComponentInParent<PlayerController>().IsValid() || go.GetComponentInParent<Npc>().IsValid() ) ) return;

		if ( !CreateChild( WorldTransform ) ) return;
		_exhausted = --Count == 0;
		Fire( OnTrigger, GameObject );
	}

	private bool CreateChild( Transform transform, SavedChild saved = null )
	{
		var prefab = GameObject.GetPrefab( PrefabPath );
		if ( !prefab.IsValid() )
		{
			Log.Trace( $"{GameObject.Name}: missing monster prefab '{PrefabPath}'." );
			_exhausted = true;
			return false;
		}
		var child = prefab.Clone( transform, startEnabled: false );
		child.SetParent( Map.GameObject, true );
		var npc = child.GetComponent<Npc>( true );
		child.Name = string.IsNullOrEmpty( ChildName ) ? ChildClass : ChildName;
		if ( npc.IsValid() )
		{
			var actor = child.AddComponent<Monster>();
			actor.Npc = npc;
			actor.Renderer = npc.Renderer;
			actor.Map = Map;
			actor.TargetName = ChildName;
			actor.SpawnedByMaker = true;
			if ( !string.IsNullOrEmpty( ChildName ) ) Map.Entities.Add( actor );
			if ( HitMonsterClip ) MonsterClip.Restrict( child );
			npc.FadeCorpse = _fadeChildren;
			if ( ChildProperties is not null )
			{
				var entity = new Bsp.Entity( ChildProperties );
				actor.ApplyTriggerProperties( entity );
				if ( npc is ConditionZeroDeletedScenes.CampaignSoldier )
				{
					npc.Body = entity.GetInt( "body" );
					npc.Skin = entity.GetInt( "skin" );
					npc.FadeCorpse |= entity.GetInt( "deathfade" ) != 0;
				}
				if ( entity.GetFloat( "health" ) > 0 ) npc.Health = entity.GetFloat( "health" );
				npc.ApplyMapProperties( entity );
				npc.ApplyMapModel( entity );

			}
			if ( saved is not null )
			{
				if ( saved.Health.HasValue ) npc.Health = saved.Health.Value;
				npc.RestoreMagazine( saved.Magazine );
				ConditionZeroDeletedScenes.KeyValueChanger.Restore( actor, saved.CampaignChanges );
				actor.RestoreCampaign( saved.CampaignActor );
			}
		}
		else if ( !string.IsNullOrEmpty( ChildName ) )
		{
			var marker = child.AddComponent<Relay>();
			marker.Map = Map;
			marker.TargetName = ChildName;
			Map.Entities.Add( marker );
		}
		_children.Add( child );
		child.Enabled = true;
		child.NetworkSpawn( true, null );
		return true;
	}
}
