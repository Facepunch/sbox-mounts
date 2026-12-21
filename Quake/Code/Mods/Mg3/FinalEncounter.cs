namespace Quake.Mods.Mg3;

[Hide]
public sealed class FinalEncounter : Component, Component.IDamageable
{
	[Property] public Chthon Boss { get; set; }
	[Property] public string StartMap { get; set; }
	[Property] public string NewGameMap { get; set; }
	[Property] public string RematchMap { get; set; }
	[Property] public string Ending { get; set; }
	[Property] public ArenaTeleport FirstArena { get; set; }
	[Property] public Doo Wave1 { get; set; }
	[Property] public Doo Wave2 { get; set; }
	[Property] public Doo Wave3 { get; set; }
	[Property] public Doo ChangeArena { get; set; }
	[Sync( SyncFlags.FromHost )] public float Health { get; set; } = 12000;
	public float MaxHealth => 12000;
	private static readonly float[] Thresholds = [1, .83f, .66f, .5f, .33f, .16f];
	private TimeUntil nextPain;
	private int stage;
	private bool reacting;

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || !Boss.IsValid() || Boss.Action != Chthon.Activity.Attack || hit.Damage <= 0 || Health <= 0 ) return;
		Health -= DamageRules.FromAttacker( hit.Damage, hit.Attacker );
		if ( Health <= 0 )
		{
			Boss.Set( Chthon.Activity.Death );
			Boss.Play( Boss.DeathSound );
			Finish();
			return;
		}
		if ( nextPain > 0 || stage >= Thresholds.Length || Health >= MaxHealth * Thresholds[stage] ) return;
		stage++;
		reacting = true;
		nextPain = 3;
		Boss.Set( stage is 4 or 6 ? Chthon.Activity.ShockB : Chthon.Activity.ShockA );
		Boss.Play( Boss.PainSound );
	}

	private async void Finish()
	{
		await GameTask.DelaySeconds( 8.9f );
		if ( !this.IsValid() || !Boss.IsValid() || !Boss.Level.IsValid() || !Boss.Level.Runes.IsValid() ) return;
		if ( !Scene.GetAllComponents<PlayerController>().Any( p => CampaignLoadout.Vitals( p ) is { Health: > 0 } ) ) return;
		var runes = Boss.Level.Runes;
		var next = StartMap;
		if ( (runes.Collected & KnightHead.Active) != 0 )
		{
			if ( (runes.Collected & KnightHead.NewGamePlus) != 0 ) next = RematchMap;
			else
			{
				next = NewGameMap;
				runes.Restart( KnightHead.Active | KnightHead.Discovered | KnightHead.NewGamePlus );
			}
		}
		Boss.Level.Begin( next, false, ending: Ending, restartCampaign: next == NewGameMap );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !reacting || !Boss.IsValid() || Boss.Action != Chthon.Activity.Attack ) return;
		reacting = false;
		var output = stage switch { 2 => Wave1, 3 => ChangeArena, 4 => Wave2, 5 => Wave3, _ => null };
		if ( stage == 3 ) Boss.Set( Chthon.Activity.Dormant );
		if ( output is not null ) this.RunDoo( output, c => c.SetArgument( "user", GameObject ) );
		if ( stage == 3 && FirstArena.IsValid() ) FirstArena.Activate();
	}
}
