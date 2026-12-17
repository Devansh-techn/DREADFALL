using UnityEngine;

/// <summary>Sanctuary stations: the Ancient Crystal (character and upgrades), the Armory (inventory and equipment) and the Shrine of the Lost (Lost Cache).</summary>
public class RogueliteHubStation : RogueliteInteractable
{
    public MenuPanel panel;

    public override string Prompt
    {
        get
        {
            var m = RogueliteGameManager.Instance;
            switch (panel)
            {
                case MenuPanel.Character:
                    int pts = m != null ? RogueliteItems.AttributePointsAvailable(m.Profile) : 0;
                    return "Commune with the Ancient Crystal" + (pts > 0 ? " (" + pts + " attribute point" + (pts == 1 ? "" : "s") + ")" : "");
                case MenuPanel.Inventory: return "Open the Armory (equipment)";
                case MenuPanel.LostCache: return m != null && m.Profile.lostCache.present ? "Recover your Lost Cache (" + m.Profile.lostCache.gold + " gold)" : "Shrine of the Lost (no cache waiting)";
            }
            return "Use";
        }
    }

    public override void Interact() { RogueliteMenus.Open(panel); }

    public static void Build(Transform root, RogueliteLook look)
    {
        // Ancient Crystal: the dais at the centre is solid; this trigger lets E reach it from all sides.
        var crystal = new GameObject("Station: Ancient Crystal");
        crystal.transform.SetParent(root, false);
        var cc = crystal.AddComponent<BoxCollider>();
        cc.isTrigger = true; cc.center = new Vector3(0, 1.2f, 0); cc.size = new Vector3(5.4f, 2.4f, 5.4f);
        crystal.AddComponent<RogueliteHubStation>().panel = MenuPanel.Character;

        // Armory: weapon rack and armour stand.
        Vector3 ap = new Vector3(-7.4f, 0, -5.6f);
        var armory = new GameObject("Station: Armory");
        armory.transform.SetParent(root, false);
        armory.transform.position = ap;
        armory.transform.rotation = Quaternion.LookRotation(-new Vector3(ap.x, 0, ap.z).normalized);
        var b = new RogueliteModelBuilder { uvScale = .8f };
        b.Box(look.wood, Matrix4x4.Translate(new Vector3(0, .9f, 0)), new Vector3(2.4f, .12f, .5f), .02f);
        b.Box(look.wood, Matrix4x4.Translate(new Vector3(0, .1f, 0)), new Vector3(2.6f, .2f, .7f), .03f);
        for (int s = -1; s <= 1; s += 2) b.Box(look.wood, Matrix4x4.Translate(new Vector3(s * 1.15f, .9f, 0)), new Vector3(.14f, 1.8f, .14f), .02f);
        for (int k = 0; k < 4; k++)
        {
            float x = -.8f + k * .53f;
            b.Box(look.metal, Matrix4x4.TRS(new Vector3(x, 1.05f, .05f), Quaternion.Euler(0, 0, k % 2 == 0 ? 4 : -4), Vector3.one), new Vector3(.07f, 1.5f, .03f), .01f);
            b.Box(look.gold, Matrix4x4.Translate(new Vector3(x, .35f, .05f)), new Vector3(.26f, .05f, .06f), .01f);
        }
        b.Lathe(look.metal, Matrix4x4.Translate(new Vector3(1.6f, 0, .3f)), new[] { new Vector2(.25f, 0), new Vector2(.08f, .2f), new Vector2(.08f, 1.1f), new Vector2(.36f, 1.2f), new Vector2(.32f, 1.6f), new Vector2(.14f, 1.75f) }, 10, true);
        b.Build(armory.transform, "Armory", true);
        var ac = armory.AddComponent<BoxCollider>();
        ac.center = new Vector3(.3f, 1f, 0); ac.size = new Vector3(3.6f, 2f, 1.1f);
        armory.AddComponent<RogueliteHubStation>().panel = MenuPanel.Inventory;
        RogueliteFeedback.CreateLabel("ARMORY", ap + Vector3.up * 2.7f, new Color(.95f, .8f, .5f), .04f, root, true);

        // Shrine of the Lost: pedestal with a ghostly flame that burns only while a Lost Cache waits.
        Vector3 sp = new Vector3(7.4f, 0, -5.6f);
        var shrine = new GameObject("Station: Shrine of the Lost");
        shrine.transform.SetParent(root, false);
        shrine.transform.position = sp;
        var sb = new RogueliteModelBuilder { uvScale = .8f };
        sb.Cylinder(look.trim, Matrix4x4.identity, .9f, .8f, 0f, .25f, 12, true, false);
        sb.Lathe(look.wall, Matrix4x4.Translate(Vector3.up * .25f), new[] { new Vector2(.45f, 0), new Vector2(.3f, .3f), new Vector2(.3f, .9f), new Vector2(.6f, 1.05f), new Vector2(.55f, 1.2f) }, 12, true);
        sb.Build(shrine.transform, "Shrine", true);
        var scol = shrine.AddComponent<CapsuleCollider>();
        scol.center = new Vector3(0, .7f, 0); scol.height = 1.4f; scol.radius = .75f;
        shrine.AddComponent<RogueliteHubStation>().panel = MenuPanel.LostCache;
        var m = RogueliteGameManager.Instance;
        bool cache = m != null && m.Profile != null && m.Profile.lostCache.present;
        if (cache)
        {
            var flame = RogueliteParticles.Create(shrine.transform, "LostFlame", sp + Vector3.up * 1.3f, true, 60);
            flame.shape = RogueliteParticles.Shape.Box; flame.boxSize = new Vector3(.35f, .05f, .35f); flame.rate = 26; flame.lifetime = new Vector2(.6f, 1.1f);
            flame.size = new Vector2(.1f, .22f); flame.velocity = Vector3.up * 1.2f; flame.velocityRandom = new Vector3(.15f, .3f, .15f);
            flame.color = RogueliteParticles.Fade(new Color(.5f, .8f, 1f), new Color(.2f, .3f, 1f));
            var l = new GameObject("LostFlameLight", typeof(Light)).GetComponent<Light>();
            l.transform.SetParent(shrine.transform, false); l.transform.localPosition = Vector3.up * 1.8f; l.type = LightType.Point; l.color = new Color(.5f, .75f, 1f); l.range = 6f; l.intensity = 1.8f;
            l.gameObject.AddComponent<RogueliteFlicker>().baseIntensity = 1.8f;
        }
        RogueliteFeedback.CreateLabel(cache ? "LOST CACHE" : "SHRINE OF THE LOST", sp + Vector3.up * 2.6f, cache ? new Color(.6f, .85f, 1f) : new Color(.7f, .7f, .75f), .04f, root, true);
    }
}
