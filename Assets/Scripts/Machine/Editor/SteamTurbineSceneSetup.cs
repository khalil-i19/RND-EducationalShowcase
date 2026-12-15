using System.Collections.Generic;
using System.Text;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;
using UnityEngine.UIElements;

/// <summary>
/// Wires the steam turbine of Scenes/Main.unity (Tools > Showcase > Wire Steam Turbine). Safe to run again: it creates
/// what is missing, and keeps texts, splines, steps and settings that are already there.
/// - Machine/Turbine System: SteamTurbineMachine, RotorSpin, FlowSequence, DisassemblySequence, CutawayView, with the
///   steam paths, the shaft axis and the cut volume below it. Outside the model, so the hologram reveal ignores it.
/// - Steam Turbine: overview text, one InteractablePart with a description per component, rotor and lower casings exempt from cutouts.
/// - UI/MachineControlPanel, added to the pointer blockers; PartInfoPanel gets the viewer (overview).
/// Only here are node names and coordinates of this model used; the components themselves work from references.
/// </summary>
static class SteamTurbineSceneSetup
{
    const string ScenePath = "Assets/Scenes/Main.unity";
    const string SteamFolder = "Assets/Graphics/Material/Steam/";
    const string DetailPath = "Assets/Graphics/Texture/Water/WaterDetail.png";
    const string ControlUxml = "Assets/Graphics/UI/UXML/MachineControlPanel.uxml";
    const string Log = "[SteamTurbineSetup] ";

    const float ShaftY = -3.238f;

    static StringBuilder report;
    static Transform model;

    #region CONTENT
    const string Overview =
        "A steam turbine turns the energy of hot, high-pressure steam into rotation, and the generator on the same shaft turns that rotation into electricity.\n\n" +
        "Steam passes the <b>high-pressure (HP)</b>, <b>intermediate-pressure (IP)</b> and <b>low-pressure (LP)</b> cylinders in turn, through the pipes on top. " +
        "It expands on the way, so the blades and casings get larger from HP to LP.\n\n" +
        "<b>Try it</b>\n" +
        "- Start the engine, then open the cutaway to follow the steam.\n" +
        "- Disassemble it into pipes, covers and rotors.\n" +
        "- Click any part to learn what it does.";

    struct Info
    {
        public string node, oldName, name, category, text;
        public Info(string node, string oldName, string name, string category, string text)
        {
            this.node = node; this.oldName = oldName; this.name = name; this.category = category; this.text = text;
        }
    }

    // oldName: what PartInteractionSceneSetup generated from the node name. Replaced; anything else is the user's.
    static readonly Info[] Parts =
    {
        new Info("Mesin", "Machine", "Rotor Line", "Rotor",
            "Everything that turns: the HP, IP and LP rotors, bolted together by couplings into one shaft that drives the generator.\n\nIn a 50 Hz power grid it runs at 3,000 revolutions per minute. Here it turns much slower, so you can see the blades.\n\nClick again to pick a single rotor."),
        new Info("Mesin_Turbin_Atas", "Upper Turbine", "Upper Casing", "Casing",
            "The top halves of the three cylinders. A casing is split horizontally at shaft height, so the covers can be unbolted and lifted off to reach the rotor.\n\nClick again to pick a single cover."),
        new Info("Mesin_Turbin_Bawh", "Lower Turbine", "Lower Casing", "Casing",
            "The bottom halves of the cylinders. They stay on the foundation, carry the weight of the machine and hold the bearings the rotor rests on.\n\nClick again to pick a single section."),
        new Info("Pipa", "Pipe", "Crossover Pipes", "Piping",
            "Two pipes that carry steam from one cylinder to the next: HP to IP, and IP to LP.\n\nThey are the first parts to come off when the turbine is opened, because they sit on top of the covers.\n\nClick again to pick a single pipe."),

        new Info("Steam_Turbine:Pipa_1", null, "HP-IP Crossover Pipe", "Piping",
            "Takes the steam that leaves the high-pressure cylinder to the inlet of the intermediate-pressure cylinder.\n\nThe wide bends keep the pressure loss low. In many power stations the steam is reheated in the boiler on this stretch."),
        new Info("Steam_Turbine:Pipa_2", null, "IP-LP Crossover Pipe", "Piping",
            "Brings steam from the intermediate-pressure cylinder to the middle of the low-pressure cylinder, where it splits in two.\n\nThe pressure is already low here, so the steam needs a large cross-section."),

        new Info("Steam_Turbine:Mesin_tabung_5", null, "HP Cover", "Casing",
            "Upper half of the high-pressure cylinder. It holds back the highest pressure and temperature in the machine, so it is thick-walled and closely bolted.\n\nThe fixed guide blades inside it steer steam onto the rotor blades."),
        new Info("Steam_Turbine:Mesin_tabung_6", null, "IP Cover", "Casing",
            "Upper half of the intermediate-pressure cylinder, with the openings for both crossover pipes: inlet on one end, outlet on the other."),
        new Info("Steam_Turbine:Mesin_tabung_2", null, "LP Cover", "Casing",
            "Upper half of the low-pressure cylinder, also called the hood. It is the largest cover because the steam has expanded to many times its original volume.\n\nInside it is below atmospheric pressure, so the hood keeps air out rather than steam in."),

        new Info("Steam_Turbine:Mesin_3", null, "HP Rotor", "Rotor",
            "The high-pressure rotor: many rows of short blades, because the steam is dense and takes up little room.\n\nThe blades get slightly longer towards the outlet as the steam expands."),
        new Info("Steam_Turbine:Mesin_2", null, "IP Rotor", "Rotor",
            "The intermediate-pressure rotor. Steam enters at the short blades and leaves at the long ones: you can read the expansion from the cone they form."),
        new Info("Steam_Turbine:Mesin_1", null, "LP Rotor", "Rotor",
            "The low-pressure rotor has the longest blades of the machine. Steam enters in the middle and flows out to both ends, so the sideways push on the two halves cancels out.\n\nThe tips of the last row are the fastest moving parts of a turbine."),
        new Info("Steam_Turbine:Mesin_7", null, "HP-IP Coupling", "Shaft",
            "Connects the high- and intermediate-pressure rotors so that they turn as one."),
        new Info("Steam_Turbine:Mesin_6", null, "Front Shaft End", "Shaft",
            "The free end of the shaft. Speed sensors and the overspeed protection are usually placed here."),
        new Info("Steam_Turbine:Mesin_8", null, "IP-LP Coupling", "Shaft",
            "Connects the intermediate- and low-pressure rotors. It passes on all the torque made by the HP and IP stages."),
        new Info("Steam_Turbine:Mesin_4", null, "LP Shaft End", "Shaft",
            "The stretch of shaft that leaves the low-pressure casing. Seals around it keep air from leaking into the low-pressure cylinder."),
        new Info("Steam_Turbine:Mesin_5", null, "Front Standard Linkage", "Control",
            "Part of the front standard, at the high-pressure end, where the speed control and protection equipment sits. It doesn't turn with the shaft."),

        new Info("Steam_Turbine:Mesin_tabung_7", null, "HP Lower Casing", "Casing",
            "Lower half of the high-pressure cylinder, with its supports and the steam connections below."),
        new Info("Steam_Turbine:Mesin_tabung_4", null, "IP Lower Casing", "Casing",
            "Lower half of the intermediate-pressure cylinder. Pipes below it can draw off some of the steam to preheat the boiler's feed water."),
        new Info("Steam_Turbine:Mesin_tabung_1", null, "LP Lower Casing", "Casing",
            "Lower half of the low-pressure cylinder. Spent steam leaves downwards into the condenser, where it turns back into water and returns to the boiler."),
        new Info("Steam_Turbine:Tutup", null, "End Cap", "Casing",
            "Closes the front end of the high-pressure casing around the shaft."),
        new Info("Steam_Turbine:Mesin", null, "Generator", "Generator",
            "Driven by the turbine shaft. A magnet field turns inside copper windings and produces electricity: the reason for the whole machine."),
    };

    struct StepInfo
    {
        public string label;
        public string[] nodes;
        public Vector3 offset, rotation;
        public float delay;
        public StepInfo(string label, float delay, Vector3 offset, Vector3 rotation, params string[] nodes)
        {
            this.label = label; this.delay = delay; this.offset = offset; this.rotation = rotation; this.nodes = nodes;
        }
    }

    // Pipes lie flat on the outside, covers stand between them and the machine, rotors go to the other side.
    static readonly StepInfo[] Steps =
    {
        new StepInfo("HP-IP crossover pipe", 0f, new Vector3(6.9f, 0f, 0f), new Vector3(0f, 0f, -90f), "Steam_Turbine:Pipa_1"),
        new StepInfo("IP-LP crossover pipe", 0.9f, new Vector3(6.9f, 0f, 0f), new Vector3(0f, 0f, -90f), "Steam_Turbine:Pipa_2"),
        new StepInfo("HP cover", 1.5f, new Vector3(3.6f, 0f, 0f), Vector3.zero, "Steam_Turbine:Mesin_tabung_5"),
        new StepInfo("IP cover", 0.9f, new Vector3(3.6f, 0f, 0f), Vector3.zero, "Steam_Turbine:Mesin_tabung_6"),
        new StepInfo("LP cover", 0.9f, new Vector3(3.6f, 0f, 0f), Vector3.zero, "Steam_Turbine:Mesin_tabung_2"),
        new StepInfo("HP rotor", 1.5f, new Vector3(-3.4f, 0f, 0f), Vector3.zero, "Steam_Turbine:Mesin_3", "Steam_Turbine:Mesin_6", "Steam_Turbine:Mesin_7"),
        new StepInfo("IP rotor", 0.9f, new Vector3(-3.4f, 0f, 0f), Vector3.zero, "Steam_Turbine:Mesin_2", "Steam_Turbine:Mesin_8"),
        new StepInfo("LP rotor", 0.9f, new Vector3(-3.4f, 0f, 0f), Vector3.zero, "Steam_Turbine:Mesin_1", "Steam_Turbine:Mesin_4"),
    };

    static readonly string[] RotorNodes =
    {
        "Steam_Turbine:Mesin_1", "Steam_Turbine:Mesin_2", "Steam_Turbine:Mesin_3", "Steam_Turbine:Mesin_4",
        "Steam_Turbine:Mesin_6", "Steam_Turbine:Mesin_7", "Steam_Turbine:Mesin_8",
    };
    #endregion

    [MenuItem("Tools/Showcase/Wire Steam Turbine")]
    static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (SceneManager.GetActiveScene().path != ScenePath)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(ScenePath);
        }

        ShowcaseViewable viewable = null;
        foreach (ShowcaseViewable v in Object.FindObjectsByType<ShowcaseViewable>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (v.name == "Steam Turbine") viewable = v;
        }
        var controller = Object.FindAnyObjectByType<PartInteractionController>(FindObjectsInactive.Include);
        var view = Object.FindAnyObjectByType<SceneViewController>(FindObjectsInactive.Include);
        var viewer = Object.FindAnyObjectByType<ShowcaseViewer>(FindObjectsInactive.Include);
        var infoPanel = Object.FindAnyObjectByType<PartInfoPanel>(FindObjectsInactive.Include);
        if (viewable == null || controller == null || view == null || viewer == null || infoPanel == null)
        {
            Debug.LogError(Log + "Needs the Steam Turbine viewable, PartInteractionController, SceneViewController, ShowcaseViewer and PartInfoPanel in the scene.");
            return;
        }

        report = new StringBuilder(Log + "Done. Scene marked dirty: save it to keep the changes.\n");
        model = viewable.transform;
        Undo.SetCurrentGroupName("Wire Steam Turbine");
        int undoGroup = Undo.GetCurrentGroup();

        SetOverview(viewable);
        SetParts();
        SteamTurbineMachine machine = SetMachine(viewable, view);
        SetUI(machine, infoPanel, viewer, view, controller);

        Undo.CollapseUndoOperations(undoGroup);
        EditorSceneManager.MarkSceneDirty(model.gameObject.scene);
        Debug.Log(report.ToString());
    }

    #region MODEL
    static void SetOverview(ShowcaseViewable viewable)
    {
        var so = new SerializedObject(viewable);
        SetRefIfEmpty(so, "reveal", viewable.GetComponent<HologramReveal>());
        SetTextIfEmpty(so, "title", "Steam Turbine");
        SetTextIfEmpty(so, "category", "Machine Parts");
        SetTextIfEmpty(so, "description", Overview);
        so.ApplyModifiedProperties();
    }

    static void SetParts()
    {
        int added = 0;
        foreach (Info info in Parts)
        {
            Transform node = Find(info.node);
            if (node == null) continue;
            if (!node.TryGetComponent(out InteractablePart part))
            {
                part = Undo.AddComponent<InteractablePart>(node.gameObject);
                added++;
            }
            var so = new SerializedObject(part);
            SerializedProperty name = so.FindProperty("partName"), text = so.FindProperty("description");
            bool untouched = string.IsNullOrEmpty(name.stringValue) || name.stringValue == node.name || name.stringValue == info.oldName;
            if (untouched)
            {
                name.stringValue = info.name;
                so.FindProperty("category").stringValue = info.category;
            }
            if (string.IsNullOrEmpty(text.stringValue)) text.stringValue = info.text;
            so.ApplyModifiedProperties();
        }

        // Shaft pieces travel with a rotor, so they are sub-parts of it.
        foreach (StepInfo step in Steps)
        {
            Transform main = Find(step.nodes[0]);
            if (main == null) continue;
            var so = new SerializedObject(main.GetComponent<InteractablePart>());
            for (int i = 1; i < step.nodes.Length; i++)
            {
                Transform node = Find(step.nodes[i]);
                if (node != null) AddToArray(so.FindProperty("subParts"), node.GetComponent<InteractablePart>());
            }
            so.ApplyModifiedProperties();
        }

        // The cutaway opens covers and pipes only: the rotors stay whole, resting in whole lower casings.
        foreach (string name in new[] { "Mesin", "Mesin_Turbin_Bawh" })
        {
            Transform node = Find(name);
            if (node != null && node.GetComponent<CutoutExempt>() == null) Undo.AddComponent<CutoutExempt>(node.gameObject);
        }
        report.AppendLine($"~ Steam Turbine: overview, {Parts.Length} parts described ({added} new), rotor and lower casings exempt from cutouts");
    }
    #endregion

    #region MACHINE
    static SteamTurbineMachine SetMachine(ShowcaseViewable viewable, SceneViewController view)
    {
        Transform system = Child(model.parent, "Turbine System", true);
        var rotor = GetOrAdd<RotorSpin>(system);
        var steam = GetOrAdd<FlowSequence>(system);
        var disassembly = GetOrAdd<DisassemblySequence>(system);
        var machine = GetOrAdd<SteamTurbineMachine>(system);

        // Shaft
        Transform axis = system.Find("Shaft Axis");
        if (axis == null)
        {
            axis = Child(system, "Shaft Axis", true);
            axis.localPosition = new Vector3(0.004f, ShaftY, 0f);
        }
        var rotorSo = new SerializedObject(rotor);
        SetRefIfEmpty(rotorSo, "axis", axis);
        SerializedProperty rotorParts = rotorSo.FindProperty("parts");
        if (rotorParts.arraySize == 0) foreach (string node in RotorNodes) AddToArray(rotorParts, Find(node));
        rotorSo.ApplyModifiedProperties();

        SetCutaway(system);
        SetSteam(system, steam);

        // Steps
        var stepsSo = new SerializedObject(disassembly);
        SetRefIfEmpty(stepsSo, "machine", model);
        SerializedProperty steps = stepsSo.FindProperty("steps");
        if (steps.arraySize == 0)
        {
            steps.arraySize = Steps.Length;
            for (int i = 0; i < Steps.Length; i++)
            {
                SerializedProperty step = steps.GetArrayElementAtIndex(i);
                step.FindPropertyRelative("label").stringValue = Steps[i].label;
                step.FindPropertyRelative("groundOffset").vector3Value = Steps[i].offset;
                step.FindPropertyRelative("groundRotation").vector3Value = Steps[i].rotation;
                step.FindPropertyRelative("delay").floatValue = Steps[i].delay;
                SerializedProperty parts = step.FindPropertyRelative("parts");
                parts.arraySize = 0;
                foreach (string node in Steps[i].nodes) AddToArray(parts, Find(node));
            }
        }
        stepsSo.ApplyModifiedProperties();

        var so = new SerializedObject(machine);
        SetRefIfEmpty(so, "viewable", viewable);
        SetRefIfEmpty(so, "rotor", rotor);
        SetRefIfEmpty(so, "steam", steam);
        SetRefIfEmpty(so, "cutaway", system.GetComponentInChildren<CutawayView>(true));
        SetRefIfEmpty(so, "disassembly", disassembly);
        SetRefIfEmpty(so, "view", view);
        so.ApplyModifiedProperties();
        report.AppendLine("~ Machine/Turbine System: engine, steam, cutaway, disassembly steps");
        return machine;
    }

    static void SetCutaway(Transform system)
    {
        var view = system.GetComponentInChildren<CutawayView>(true);
        if (view == null) view = AddCutaway(system);

        var so = new SerializedObject(view);
        SerializedProperty hollows = so.FindProperty("hollows");
        if (hollows.arraySize > 0) return;
        // The LP cover is modelled solid, with a flat floor at shaft height and a tunnel for the shaft only. Both pass
        // through the rotor. This box stays inside its round outer wall and its end walls.
        AddToArray(hollows, AddCut(view.transform, "LP Cover Hollow", new Vector3(0f, -2.98f, -2.555f), new Vector3(2.4f, 0.58f, 3.03f)));
        so.ApplyModifiedProperties();
    }

    static CutawayView AddCutaway(Transform system)
    {
        Transform cut = Child(system, "Cutaway", true);
        // The three cylinders and the pipes, up to (not including) the generator.
        CutoutVolume volume = AddCut(cut, "Cut Volume", new Vector3(0.85f, -2.35f, 1.29f), new Vector3(1.7f, 5.4f, 11.42f));
        var view = cut.gameObject.AddComponent<CutawayView>();
        var so = new SerializedObject(view);
        so.FindProperty("volume").objectReferenceValue = volume;
        so.ApplyModifiedProperties();
        return view;
    }

    static CutoutVolume AddCut(Transform parent, string name, Vector3 position, Vector3 scale)
    {
        Transform box = Child(parent, name, false);
        box.localPosition = position;
        box.localScale = scale;
        var volume = box.gameObject.AddComponent<CutoutVolume>();
        // Dark inside, so white steam stands out.
        var volumeSo = new SerializedObject(volume);
        volumeSo.FindProperty("modelSectionColor").colorValue = new Color(0.42f, 0.17f, 0.1f);
        volumeSo.ApplyModifiedProperties();
        return volume;
    }
    #endregion

    #region STEAM
    static void SetSteam(Transform system, FlowSequence sequence)
    {
        if (system.Find("Steam") != null) return;

        var detail = AssetDatabase.LoadAssetAtPath<Texture2D>(DetailPath);
        Material tube = GetMaterial("SteamFlow", "Showcase/SteamFlow", detail);
        Material puffs = GetMaterial("SteamPuffs", "Showcase/SteamPuffs", detail);
        Transform root = Child(system, "Steam", true);

        // Centre lines of the pipes, whose inner radius is 0.236 (steam: 0.2). HP and IP casings: 0.66 inside.
        // Along the blades: thin where they are short. (position, radius)
        FlowPath hp = Cylinder(root, "1 HP Cylinder", tube, puffs, 30, new float4(0f, ShaftY, 3.75f, 0.44f), new float4(0f, ShaftY, 4.5f, 0.5f), new float4(0f, ShaftY, 5.3f, 0.62f));
        FlowPath pipe1 = Pipe(root, "2 HP-IP Pipe", tube, puffs, 5.05f, 2.102f, -1.033f, -2.75f, -2.75f);
        FlowPath ip = Cylinder(root, "3 IP Cylinder", tube, puffs, 36, new float4(0f, ShaftY, 2.4f, 0.46f), new float4(0f, ShaftY, 1.4f, 0.5f), new float4(0f, ShaftY, 0.1f, 0.62f));
        FlowPath pipe2 = Pipe(root, "4 IP-LP Pipe", tube, puffs, 0.341f, -2.608f, -0.065f, -2.75f, -2.1f);
        FlowPath lpA = Cylinder(root, "5 LP Cylinder (generator end)", tube, puffs, 36, new float4(0f, ShaftY, -2.5f, 0.6f), new float4(0f, ShaftY, -3.2f, 0.75f), new float4(0f, ShaftY, -4.05f, 1.1f));
        FlowPath lpB = Cylinder(root, "5 LP Cylinder (IP end)", tube, puffs, 36, new float4(0f, ShaftY, -2.7f, 0.6f), new float4(0f, ShaftY, -2f, 0.75f), new float4(0f, ShaftY, -1.15f, 1.15f));

        var so = new SerializedObject(sequence);
        SerializedProperty stages = so.FindProperty("stages");
        FlowPath[][] list = { new[] { hp }, new[] { pipe1 }, new[] { ip }, new[] { pipe2 }, new[] { lpA, lpB } };
        stages.arraySize = list.Length;
        for (int i = 0; i < list.Length; i++)
        {
            SerializedProperty paths = stages.GetArrayElementAtIndex(i).FindPropertyRelative("paths");
            paths.arraySize = 0;
            foreach (FlowPath path in list[i]) AddToArray(paths, path);
        }
        so.ApplyModifiedProperties();
    }

    static FlowPath Cylinder(Transform root, string name, Material tube, Material puffs, int count, params float4[] knots)
    {
        GameObject go = NewPath(root, name, out Spline spline);
        foreach (float4 k in knots) spline.Add(k.xyz, TangentMode.AutoSmooth);
        return FinishPath(go, tube, puffs, knots[0].w, 1.1f, 32, count, new Vector2(0.14f, 0.34f), path =>
        {
            for (int i = 0; i < knots.Length; i++) path.SetThickness(i, knots[i].w / knots[0].w);
        });
    }

    /// <summary>Up out of one cylinder, along, and down into the next, with round bends (0.39 along the centre line).</summary>
    static FlowPath Pipe(Transform root, string name, Material tube, Material puffs, float fromZ, float toZ, float topY, float startY, float endY)
    {
        const float bend = 0.39f, round = bend * 0.5523f;
        GameObject go = NewPath(root, name, out Spline spline);
        float dir = Mathf.Sign(toZ - fromZ);
        var up = new float3(0f, 1f, 0f);
        var along = new float3(0f, 0f, dir);

        void Add(float y, float z, float3 direction, float before, float after) =>
            spline.Add(new BezierKnot(new float3(0f, y, z), -direction * before, direction * after, quaternion.identity), TangentMode.Broken);

        float rise = (topY - bend - startY) / 3f, run = (Mathf.Abs(toZ - fromZ) - 2f * bend) / 3f, fall = (topY - bend - endY) / 3f;
        Add(startY, fromZ, up, 0f, rise);
        Add(topY - bend, fromZ, up, rise, round);
        Add(topY, fromZ + dir * bend, along, round, run);
        Add(topY, toZ - dir * bend, along, run, round);
        Add(topY - bend, toZ, -up, round, fall);
        Add(endY, toZ, -up, fall, 0f);
        return FinishPath(go, tube, puffs, 0.2f, 1.8f, 72, 44, new Vector2(0.09f, 0.16f), path =>
        {
            // The bends of the model are coarse, so there is less room at their inner corners.
            for (int i = 1; i <= 4; i++) path.SetThickness(i, 0.82f);
        });
    }

    static GameObject NewPath(Transform root, string name, out Spline spline)
    {
        // Inactive in the scene too: FlowSequence turns paths on while steam flows. Activate one to see it while editing.
        Transform t = Child(root, name, false);
        spline = t.gameObject.AddComponent<SplineContainer>().Spline;
        spline.Clear();
        return t.gameObject;
    }

    static FlowPath FinishPath(GameObject go, Material tube, Material puffs, float radius, float speed, int samples, int count, Vector2 size, System.Action<FlowPath> edit)
    {
        var path = go.AddComponent<FlowPath>();
        var so = new SerializedObject(path);
        so.FindProperty("radius").floatValue = radius;
        so.FindProperty("flowSpeed").floatValue = speed;
        so.FindProperty("samples").intValue = samples;
        so.ApplyModifiedPropertiesWithoutUndo();
        edit?.Invoke(path);
        path.Bake();

        var surface = go.AddComponent<WaterTube>();
        so = new SerializedObject(surface);
        so.FindProperty("caps").boolValue = false;
        so.FindProperty("cutSurfaces").boolValue = false;
        so.FindProperty("sides").intValue = 24;
        so.ApplyModifiedPropertiesWithoutUndo();
        SetRenderer(surface, tube);

        Transform child = Child(go.transform, "Puffs", true);
        var cloud = child.gameObject.AddComponent<FlowBubbles>();
        so = new SerializedObject(cloud);
        so.FindProperty("count").intValue = count;
        so.FindProperty("size").vector2Value = size;
        so.FindProperty("seed").intValue = go.transform.GetSiblingIndex() + 1;
        so.ApplyModifiedPropertiesWithoutUndo();
        SetRenderer(cloud, puffs);
        return path;
    }

    static void SetRenderer(FlowRenderer flow, Material material)
    {
        var renderer = flow.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    static Material GetMaterial(string name, string shaderName, Texture detail)
    {
        string path = SteamFolder + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null) return material;
        material = new Material(Shader.Find(shaderName));
        material.SetTexture("_DetailMap", detail);
        System.IO.Directory.CreateDirectory(SteamFolder);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }
    #endregion

    #region UI
    static void SetUI(SteamTurbineMachine machine, PartInfoPanel infoPanel, ShowcaseViewer viewer, SceneViewController view, PartInteractionController controller)
    {
        var infoSo = new SerializedObject(infoPanel);
        SetRefIfEmpty(infoSo, "viewer", viewer);
        infoSo.ApplyModifiedProperties();

        var panel = Object.FindAnyObjectByType<MachineControlPanel>(FindObjectsInactive.Include);
        if (panel == null)
        {
            UIDocument sibling = infoPanel.GetComponent<UIDocument>();
            Transform t = Child(infoPanel.transform.parent, "MachineControlPanel", true);
            t.gameObject.layer = infoPanel.gameObject.layer;
            var document = t.gameObject.AddComponent<UIDocument>();
            document.panelSettings = sibling.panelSettings;
            document.sortingOrder = sibling.sortingOrder;
            document.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(ControlUxml);
            panel = t.gameObject.AddComponent<MachineControlPanel>();
            report.AppendLine("+ UI/MachineControlPanel");
        }
        UIDocument panelDocument = panel.GetComponent<UIDocument>();
        var so = new SerializedObject(panel);
        SetRefIfEmpty(so, "document", panelDocument);
        SetRefIfEmpty(so, "machine", machine);
        SetRefIfEmpty(so, "infoPanel", infoPanel);
        so.ApplyModifiedProperties();

        foreach (Object owner in new Object[] { view, controller })
        {
            var ownerSo = new SerializedObject(owner);
            AddToArray(ownerSo.FindProperty("pointerBlockers"), panelDocument);
            ownerSo.ApplyModifiedProperties();
        }
    }
    #endregion

    #region HELPERS
    static Transform Find(string node)
    {
        foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
        {
            if (t != model && t.name == node) return t;
        }
        report.AppendLine($"! \"{node}\" not found in the model");
        return null;
    }

    static Transform Child(Transform parent, string name, bool active)
    {
        Transform existing = parent.Find(name);
        if (existing != null) return existing;
        var go = new GameObject(name);
        go.SetActive(active);
        Undo.RegisterCreatedObjectUndo(go, "Create " + name);
        go.transform.SetParent(parent, false);
        return go.transform;
    }

    static T GetOrAdd<T>(Transform t) where T : Component =>
        t.TryGetComponent(out T component) ? component : Undo.AddComponent<T>(t.gameObject);

    static void SetRefIfEmpty(SerializedObject so, string field, Object value)
    {
        SerializedProperty p = so.FindProperty(field);
        if (p.objectReferenceValue == null) p.objectReferenceValue = value;
    }

    static void SetTextIfEmpty(SerializedObject so, string field, string value)
    {
        SerializedProperty p = so.FindProperty(field);
        if (string.IsNullOrEmpty(p.stringValue)) p.stringValue = value;
    }

    static void AddToArray(SerializedProperty array, Object value)
    {
        if (value == null) return;
        for (int i = 0; i < array.arraySize; i++)
        {
            if (array.GetArrayElementAtIndex(i).objectReferenceValue == value) return;
        }
        array.InsertArrayElementAtIndex(array.arraySize);
        array.GetArrayElementAtIndex(array.arraySize - 1).objectReferenceValue = value;
    }
    #endregion
}
