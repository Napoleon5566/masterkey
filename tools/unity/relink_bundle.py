"""把 bundle 對佔位資產的引用改成遊戲 bundle 裡的實際資產。

每個遊戲 bundle 對應一個佔位 bundle。Unity 建置時，引用指向佔位 bundle；這裡把外部檔案表
的 CAB 名稱與每個引用的 PathID 換成遊戲的，佔位 bundle 本身不發佈。遊戲資產不會複製進來。

map 檔格式：
  {"bundles": [{"placeholder": "<佔位 bundle 檔案>", "gameKey": "<遊戲 bundle key>",
                "assets": {"<佔位資產名稱>": {"type": "Material", "name": "<遊戲資產名稱>"}}}]}

結束碼：0 OK / 2 參數錯誤 / 3 找不到資產或結果不符 / 47 遊戲 bundle 與 baseline 不符 / 48 外部引用不在 gameBundles。

更新 baseline 分兩步：--plan-baseline 只列出差異並寫計畫；確認後 --apply-plan 才寫入，遊戲檔案變動時拒絕。
用法：
  & .venv\\Scripts\\python.exe tools/unity/relink_bundle.py --input <bundle> --map <map.json>
      --output <bundle> --game-root <StreamingAssets/Windows> [--baseline build/baseline.json]
"""
from __future__ import annotations

import argparse
import copy
import hashlib
import json
import sys
from pathlib import Path

import UnityPy

EXIT_OK, EXIT_ARGS, EXIT_FAILED, EXIT_BASELINE, EXIT_UNREGISTERED = 0, 2, 3, 47, 48
PACKER = "lz4"
CATALOG = "Windows.json"
HEADER_FIELDS = {"m_GameObject", "m_Enabled", "m_Script", "m_Name"}
BASE_COMMAND = "& .venv\\Scripts\\python.exe tools/unity/relink_bundle.py --map tools/unity/relink_map.json --game-root <root> --baseline build/baseline.json"
PLAN_HINT = BASE_COMMAND + " --input {bundle} --plan-baseline build/bundles/baseline_plan.json"
APPLY_HINT = BASE_COMMAND + " --apply-plan {plan}"


class RelinkError(Exception):
    pass


def sha256(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def serialized_file(env):
    bundle = next(iter(env.files.values()))
    return next(f for f in bundle.files.values() if hasattr(f, "objects"))


def named_objects(env) -> dict[tuple[str, str], int]:
    found: dict[tuple[str, str], int] = {}
    for obj in env.objects:
        if not obj.serialized_type or not obj.serialized_type.node:
            continue
        name = obj.read_typetree().get("m_Name")
        if name:
            found.setdefault((obj.type.name, name), obj.path_id)
    return found


def bundle_cab(path: Path) -> str:
    return serialized_file(UnityPy.load(str(path))).name


def game_bundle_section(game_root: Path, keys: list[str]) -> dict:
    return {k: {"sha256": sha256(game_root / k), "sizeBytes": (game_root / k).stat().st_size,
                "cab": bundle_cab(game_root / k)} for k in sorted(keys)}


def external_cabs(bundle: Path) -> list[str]:
    """The CAB of every other bundle this one refers to. Built-in Unity resources are not bundles."""
    target = serialized_file(UnityPy.load(str(bundle)))
    return [e.path.rsplit("/", 1)[-1] for e in target.externals if e.path.startswith("archive:/")]


def unregistered(cabs: list[str], recorded: dict) -> list[str]:
    known = {entry.get("cab") for entry in recorded.values()}
    return sorted(c for c in cabs if c not in known)


def find_keys_for_cabs(cabs: list[str], game_root: Path, start_keys: list[str]) -> dict[str, str]:
    """Look for the CABs among the dependencies of the mapped game bundles."""
    catalog = json.loads((game_root / CATALOG).read_text(encoding="utf-8"))
    candidates = list(start_keys)
    for key in start_keys:
        candidates += catalog.get(key, {}).get("Dependencies", [])
    wanted, found = set(cabs), {}
    for key in dict.fromkeys(candidates):
        path = game_root / key
        if not wanted or not path.is_file():
            continue
        cab = bundle_cab(path)
        if cab in wanted:
            found[cab] = key
            wanted.discard(cab)
    if wanted:
        raise RelinkError(f"no game bundle found for {sorted(wanted)}")
    return found


def plan_digest(section: dict) -> str:
    return hashlib.sha256(json.dumps(section, sort_keys=True).encode("utf-8")).hexdigest()


def make_plan(baseline: Path, game_root: Path, keys: list[str]) -> dict:
    """Check mode: work out the new section without touching the baseline."""
    section = game_bundle_section(game_root, keys)
    current = json.loads(baseline.read_text(encoding="utf-8")).get("gameBundles", {})
    return {"keys": sorted(keys), "digest": plan_digest(section),
            "added": sorted(k for k in section if k not in current),
            "changed": sorted(k for k in section if k in current and current[k] != section[k]),
            "removed": sorted(k for k in current if k not in section)}


def apply_plan(plan_path: Path, baseline: Path, game_root: Path) -> None:
    """Write only what the check-mode plan showed: refuse if the game files changed since."""
    plan = json.loads(plan_path.read_text(encoding="utf-8"))
    section = game_bundle_section(game_root, plan["keys"])
    if plan_digest(section) != plan["digest"]:
        raise RelinkError("game bundles changed since the plan was made; run --plan-baseline again")
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
    import baseline_io

    baseline_io.update_sections(baseline, {"gameBundles": section})


def check_baseline(baseline: Path, game_root: Path, keys: list[str]) -> None:
    recorded = json.loads(baseline.read_text(encoding="utf-8")).get("gameBundles", {})
    for key in keys:
        if key not in recorded:
            raise RelinkError(f"{key} is not in {baseline}")
        if sha256(game_root / key) != recorded[key]["sha256"]:
            raise RelinkError(f"{key} differs from {baseline}")


def resolve_targets(mapping: dict, build_dir: Path, game_root: Path) -> dict[str, dict]:
    """Return, per placeholder CAB, the game CAB and the PathID replacements."""
    plans = {}
    for entry in mapping["bundles"]:
        placeholder_env = UnityPy.load(str(build_dir / entry["placeholder"]))
        game_env = UnityPy.load(str(game_root / entry["gameKey"]))
        placeholders, game = named_objects(placeholder_env), named_objects(game_env)
        ids = {}
        for name, target in entry["assets"].items():
            source = placeholders.get((target["type"], name))
            destination = game.get((target["type"], target["name"]))
            if source is None and target["type"] == "AnimationClip":
                # 狀態改用 Masterkey 自製 clip 後，CI 不再把那個佔位 clip 放進 placeholder bundle；沒有就是沒被使用。
                print(f"[relink] unused placeholder clip {name} (replaced by an authored clip)")
                continue
            if source is None:
                raise RelinkError(f"placeholder {target['type']} {name} not found in {entry['placeholder']}")
            if destination is None:
                raise RelinkError(f"{target['type']} {target['name']} not found in {entry['gameKey']}")
            ids[source] = destination
        plans[serialized_file(placeholder_env).name] = {
            "gameCab": serialized_file(game_env).name, "gameKey": entry["gameKey"],
            "placeholder": entry["placeholder"], "ids": ids,
        }
    return plans


def _rewrite(value, file_ids: dict[int, dict]) -> int:
    changed = 0
    if isinstance(value, dict):
        plan = file_ids.get(value.get("m_FileID")) if "m_PathID" in value else None
        if plan is not None:
            if value["m_PathID"] not in plan["ids"]:
                raise RelinkError(f"reference to placeholder asset {value['m_PathID']} has no mapping")
            value["m_PathID"] = plan["ids"][value["m_PathID"]]
            return 1
        for item in value.values():
            changed += _rewrite(item, file_ids)
    elif isinstance(value, list):
        for item in value:
            changed += _rewrite(item, file_ids)
    return changed


def mapped_keys(mapping: dict) -> list[str]:
    keys = [b["gameKey"] for b in mapping["bundles"]]
    keys += [mapping[s]["gameKey"] for s in ("copyComponents", "authoredShader") if s in mapping]
    keys += [o["gameKey"] for o in mapping.get("copyComponents", {}).get("overrides", [])]
    return list(dict.fromkeys(keys))


def donor_sources(spec: dict) -> dict[str, tuple[str, str]]:
    """Script name -> (game bundle key, object name) for scripts copied from another prefab.

    the sound player comes from the 870 container (870 sounds),
    every other script still from the M203 container."""
    return {o["script"]: (o["gameKey"], o["sourceObject"]) for o in spec.get("overrides", [])}


def ensure_external(target, cab: str) -> int:
    """Return the file id of a CAB in the target's external table, adding it when needed."""
    path = f"archive:/{cab}/{cab}"
    for index, external in enumerate(target.externals, 1):
        if external.path == path:
            return index
    entry = copy.copy(target.externals[0])
    entry.path = path
    target.externals.append(entry)
    return len(target.externals)


def _script_name(file, tree: dict) -> str:
    pointer = tree["m_Script"]
    return file.objects[pointer["m_PathID"]].read_typetree()["m_ClassName"] if pointer["m_FileID"] == 0 else ""


def _game_object_names(env) -> dict[int, str]:
    return {o.path_id: o.read_typetree()["m_Name"] for o in env.objects if o.type.name == "GameObject"}


def _translate(value, source, target, added: list):
    """Copy a value from the game bundle, pointing every reference at the same game object."""
    if isinstance(value, dict):
        if "m_FileID" in value and "m_PathID" in value:
            if value["m_PathID"] == 0:
                return {"m_FileID": 0, "m_PathID": 0}
            cab = source.name if value["m_FileID"] == 0 else source.externals[value["m_FileID"] - 1].path.rsplit("/", 1)[-1]
            pointer = {"m_FileID": ensure_external(target, cab), "m_PathID": value["m_PathID"]}
            added.append(pointer)
            return pointer
        return {k: _translate(v, source, target, added) for k, v in value.items()}
    if isinstance(value, list):
        return [_translate(v, source, target, added) for v in value]
    return value


# 從遊戲 prefab 複製元件欄位（槍口特效等沿用 M203；音效改用 870）。動畫 controller 由本專案自建，
# 以 relink_map 的 keep 保留（`_originalAnimatorController`）。
def _donors(game_root: Path, key: str, object_name: str) -> tuple[dict, object]:
    game = UnityPy.load(str(game_root / key))
    source = serialized_file(game)
    names = _game_object_names(game)
    donors = {}
    for obj in game.objects:
        if obj.type.name == "MonoBehaviour":
            tree = obj.read_typetree()
            if names.get(tree["m_GameObject"]["m_PathID"]) == object_name:
                donors[_script_name(source, tree)] = (tree, source)
    return donors, source


def copy_components(env, target, spec: dict, game_root: Path, added: list) -> int:
    """Give our scripts the field values of the same scripts on the game prefab (or on an override prefab)."""
    donors, _ = _donors(game_root, spec["gameKey"], spec["sourceObject"])
    for script, (key, object_name) in donor_sources(spec).items():
        other, _ = _donors(game_root, key, object_name)
        if script not in other:
            raise RelinkError(f"{object_name} has no {script}")
        donors[script] = other[script]
    our_names = _game_object_names(env)
    keep = set(spec["keep"]) | HEADER_FIELDS
    copied = 0
    for obj in env.objects:
        if obj.type.name != "MonoBehaviour":
            continue
        tree = obj.read_typetree()
        if our_names.get(tree["m_GameObject"]["m_PathID"]) != spec["targetObject"]:
            continue
        entry = donors.get(_script_name(target, tree))
        if entry is None:
            raise RelinkError(f"{spec['sourceObject']} has no {_script_name(target, tree)}")
        donor, source = entry
        for key in tree:
            if key not in keep and key in donor:
                tree[key] = _translate(donor[key], source, target, added)
        obj.save_typetree(tree)
        copied += 1
    return copied


def drop_preload(bundle_tree: dict, path_ids: set) -> int:
    """從 AssetBundle 的預載表移除指向本檔 path_ids 的條目，並重算每個 container 的預載範圍。回傳移除幾條。"""
    table = bundle_tree["m_PreloadTable"]
    gone = [i for i, p in enumerate(table) if p["m_FileID"] == 0 and p["m_PathID"] in path_ids]
    if not gone:
        return 0
    for _, entry in bundle_tree["m_Container"]:
        start, size = entry["preloadIndex"], entry["preloadSize"]
        before = sum(1 for i in gone if i < start)
        inside = sum(1 for i in gone if start <= i < start + size)
        entry["preloadIndex"], entry["preloadSize"] = start - before, size - inside
    bundle_tree["m_PreloadTable"] = [p for i, p in enumerate(table) if i not in set(gone)]
    return len(gone)


def _refs_to(value, path_ids: set) -> bool:
    if isinstance(value, dict):
        if "m_FileID" in value and "m_PathID" in value:
            return value["m_FileID"] == 0 and value["m_PathID"] in path_ids
        return any(_refs_to(v, path_ids) for v in value.values())
    if isinstance(value, list):
        return any(_refs_to(v, path_ids) for v in value)
    return False


def drop_unused_shaders(env, target, bundle_tree: dict, current: dict) -> int:
    """apply_shader 之後，我們自己的佔位 shader 只剩預載表引用：從預載表（bundle_tree，呼叫者存回）與檔案中移除。

    UnityPy 的 save_typetree 要到整個檔案存檔才生效，之前 read_typetree 仍讀到舊內容；
    current 是這次已改寫的物件 {path_id: 改寫後的 tree}，以它為準。"""
    own = {o.path_id for o in env.objects if o.type.name == "Shader"}
    for obj in env.objects:
        if obj.path_id in own or obj.type.name == "AssetBundle" or not (obj.serialized_type and obj.serialized_type.node):
            continue
        tree = current.get(obj.path_id) or obj.read_typetree()
        if _refs_to(tree, own):
            raise RelinkError(f"{obj.type.name} {obj.path_id} still uses an authored shader")
    drop_preload(bundle_tree, own)
    for path_id in own:
        del target.objects[path_id]
    return len(own)


OWN_TEXTURE_SLOTS = ("_MainTex", "_BumpMap", "_SpecMap")  # 本專案的貼圖（tools/unity/make_textures.py）
GAME_TEXTURE_SLOTS = ("_Cube",)  # 反射用的 cubemap 沿用範本材質（M203 固定架）的，和旁邊的原廠零件反光一致


def authored_tex_envs(template_envs: list, own_envs: list, source, target, added: list) -> list:
    """自製材質的貼圖欄位：自己的貼圖保留，反射 cubemap 引用遊戲的，其他清空。缺自己的貼圖時失敗。"""
    own = dict((name, value["m_Texture"]) for name, value in own_envs)
    out = []
    for name, value in template_envs:
        if name in OWN_TEXTURE_SLOTS:
            texture = own.get(name, {"m_FileID": 0, "m_PathID": 0})
            if texture["m_FileID"] != 0 or texture["m_PathID"] == 0:
                raise RelinkError(f"authored material has no own texture in {name}")
        elif name in GAME_TEXTURE_SLOTS:
            texture = _translate(value["m_Texture"], source, target, added)
        else:
            texture = {"m_FileID": 0, "m_PathID": 0}
        out.append([name, {**value, "m_Texture": texture}])
    missing = [n for n in OWN_TEXTURE_SLOTS if n not in dict(template_envs)]
    if missing:
        raise RelinkError(f"template material has no slot {missing}")
    return out


def apply_shader(env, target, spec: dict, game_root: Path, added: list, saved: dict | None = None) -> int:
    """自製材質改用遊戲材質的 shader 與數值（顏色、光澤等），貼圖用自己的。"""
    game = UnityPy.load(str(game_root / spec["gameKey"]))
    source = serialized_file(game)
    template = next((o.read_typetree() for o in game.objects if o.type.name == "Material" and o.read_typetree()["m_Name"] == spec["material"]), None)
    if template is None:
        raise RelinkError(f"material {spec['material']} not found in {spec['gameKey']}")
    changed = 0
    for obj in env.objects:
        if obj.type.name != "Material":
            continue
        tree = obj.read_typetree()
        if tree["m_Name"] not in spec["materials"]:
            continue
        own_envs = tree["m_SavedProperties"]["m_TexEnvs"]
        tree["m_Shader"] = _translate(template["m_Shader"], source, target, added)
        properties = copy.deepcopy(template["m_SavedProperties"])
        try:
            properties["m_TexEnvs"] = authored_tex_envs(template["m_SavedProperties"]["m_TexEnvs"], own_envs, source, target, added)
        except RelinkError as exc:
            raise RelinkError(f"{tree['m_Name']}: {exc}") from None
        tree["m_SavedProperties"] = properties
        for key in ("m_ValidKeywords", "m_InvalidKeywords", "m_CustomRenderQueue", "m_StringTagMap", "m_DisabledShaderPasses"):
            if key in tree and key in template:
                tree[key] = copy.deepcopy(template[key])
        obj.save_typetree(tree)
        if saved is not None:
            saved[obj.path_id] = tree
        changed += 1
    if changed != len(spec["materials"]):
        raise RelinkError(f"expected {len(spec['materials'])} authored materials, found {changed}")
    return changed


def relink(source: Path, mapping: dict, game_root: Path, output: Path) -> dict:
    plans = resolve_targets(mapping, source.parent, game_root)
    env = UnityPy.load(str(source))
    target = serialized_file(env)
    file_ids = {}
    for index, external in enumerate(target.externals, 1):
        cab = external.path.rsplit("/", 1)[-1]
        if cab in plans:
            file_ids[index] = plans[cab]
            game_cab = plans[cab]["gameCab"]
            external.path = f"archive:/{game_cab}/{game_cab}"
    if len(file_ids) != len(plans):
        raise RelinkError(f"bundle references {len(file_ids)} placeholder bundle(s), map has {len(plans)}")

    rewritten = 0
    for obj in env.objects:
        if not obj.serialized_type or not obj.serialized_type.node or obj.type.name == "AssetBundle":
            continue
        tree = obj.read_typetree()
        count = _rewrite(tree, file_ids)
        if count:
            obj.save_typetree(tree)
            rewritten += count

    added: list = []
    copied = copy_components(env, target, mapping["copyComponents"], game_root, added) if "copyComponents" in mapping else 0
    materials: dict = {}
    shaded = apply_shader(env, target, mapping["authoredShader"], game_root, added, materials) if "authoredShader" in mapping else 0

    cabs = [e.path.rsplit("/", 1)[-1] for e in target.externals if e.path.startswith("archive:/")]
    keys = find_keys_for_cabs(cabs, game_root, mapped_keys(mapping))
    bundle_object = next(o for o in env.objects if o.type.name == "AssetBundle")
    tree = bundle_object.read_typetree()
    tree["m_PreloadTable"] = _rewrite_preload(tree["m_PreloadTable"], file_ids) + added
    tree["m_Dependencies"] = sorted(keys.values())
    main = next(entry for name, entry in tree["m_Container"] if name.endswith(mapping["mainAsset"])) if "mainAsset" in mapping else None
    if main is not None:
        main["preloadSize"] = len(tree["m_PreloadTable"]) - main["preloadIndex"]
    dropped = drop_unused_shaders(env, target, tree, materials) if shaded else 0
    bundle_object.save_typetree(tree)

    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_bytes(next(iter(env.files.values())).save(packer=PACKER))
    return {"references": rewritten, "copied": copied, "materials": shaded, "droppedShaders": dropped, "dependencies": sorted(keys.values())}


def _rewrite_preload(table: list, file_ids: dict) -> list:
    _rewrite(table, file_ids)
    return table


def verify(output: Path, mapping: dict, game_root: Path, dependencies: list[str]) -> list[str]:
    """Check that every external reference in the result lands on a real game object."""
    problems = []
    env = UnityPy.load(str(output))
    target = serialized_file(env)
    games = {}
    for key in dict.fromkeys([b["gameKey"] for b in mapping["bundles"]] + dependencies):
        game_env = UnityPy.load(str(game_root / key))
        games[serialized_file(game_env).name] = serialized_file(game_env)
    externals = {i: e.path.rsplit("/", 1)[-1] for i, e in enumerate(target.externals, 1)}

    def walk(value, where):
        if isinstance(value, dict):
            if "m_FileID" in value and "m_PathID" in value:
                cab = externals.get(value["m_FileID"])
                if cab in games and value["m_PathID"] not in games[cab].objects:
                    problems.append(f"{where}: {cab} has no object {value['m_PathID']}")
                return
            for key, item in value.items():
                walk(item, f"{where}.{key}")
        elif isinstance(value, list):
            for item in value:
                walk(item, where)

    for obj in env.objects:
        if obj.serialized_type and obj.serialized_type.node:
            walk(obj.read_typetree(), obj.type.name)
    return problems


def plan_command(args) -> int:
    mapping = json.loads(args.map.read_text(encoding="utf-8"))
    keys = mapped_keys(mapping)
    if args.input:
        keys += find_keys_for_cabs(external_cabs(args.input), args.game_root, keys).values()
    plan = make_plan(args.baseline, args.game_root, list(dict.fromkeys(keys)))
    args.plan_baseline.parent.mkdir(parents=True, exist_ok=True)
    args.plan_baseline.write_text(json.dumps(plan, indent=2), encoding="utf-8")
    for label in ("added", "changed", "removed"):
        for key in plan[label]:
            print(f"[relink] {label}: {key}")
    print(f"[relink] plan written, baseline not changed. To apply: {APPLY_HINT.format(plan=args.plan_baseline)}")
    return EXIT_OK


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser()
    for name in ("map", "game-root"):
        parser.add_argument(f"--{name}", required=True, type=Path)
    parser.add_argument("--input", type=Path)
    parser.add_argument("--output", type=Path)
    parser.add_argument("--baseline", type=Path)
    parser.add_argument("--plan-baseline", type=Path, help="check mode: write a plan, leave the baseline alone")
    parser.add_argument("--apply-plan", type=Path, help="write the baseline from a plan made by --plan-baseline")
    parser.add_argument("--dependencies-out", type=Path, help="write the game bundle keys of the result, one per line")
    args = parser.parse_args(argv)
    if not args.map.is_file() or not args.game_root.is_dir():
        print("[relink] ERROR: map or game root is missing")
        return EXIT_ARGS
    if (args.plan_baseline or args.apply_plan) and not args.baseline:
        print("[relink] ERROR: --plan-baseline and --apply-plan need --baseline")
        return EXIT_ARGS
    try:
        if args.plan_baseline:
            return plan_command(args)
        if args.apply_plan:
            apply_plan(args.apply_plan, args.baseline, args.game_root)
            print("[relink] baseline updated")
            return EXIT_OK
    except RelinkError as exc:
        print(f"[relink] FAILED: {exc}")
        return EXIT_FAILED
    if not args.input or not args.output or not args.input.is_file():
        print("[relink] ERROR: input is missing")
        return EXIT_ARGS
    mapping = json.loads(args.map.read_text(encoding="utf-8"))
    try:
        if args.baseline:
            check_baseline(args.baseline, args.game_root, mapped_keys(mapping))
    except RelinkError as exc:
        print(f"[relink] FAILED: {exc}")
        return EXIT_BASELINE
    try:
        result = relink(args.input, mapping, args.game_root, args.output)
    except RelinkError as exc:
        print(f"[relink] FAILED: {exc}")
        return EXIT_FAILED
    problems = verify(args.output, mapping, args.game_root, result["dependencies"])
    for problem in problems:
        print(f"[relink] {problem}")
    if problems:
        return EXIT_FAILED
    if args.baseline:
        recorded = json.loads(args.baseline.read_text(encoding="utf-8")).get("gameBundles", {})
        missing = unregistered(external_cabs(args.output), recorded)
        if missing:
            print(f"[relink] FAILED: external references not in gameBundles: {missing}")
            print(f"[relink] check them with: {PLAN_HINT.format(bundle=args.output)}")
            return EXIT_UNREGISTERED
    if args.dependencies_out:
        extra = [mapping["copyComponents"]["gameKey"]] if "copyComponents" in mapping else []
        extra += [o["gameKey"] for o in mapping.get("copyComponents", {}).get("overrides", [])]
        args.dependencies_out.write_text("\n".join(dict.fromkeys(result["dependencies"] + extra)) + "\n", encoding="utf-8", newline="\n")
    print(f"[relink] OK: {result['references']} references, {result['copied']} scripts, "
          f"{result['materials']} materials, {result['droppedShaders']} unused shader(s) dropped, {len(result['dependencies'])} dependencies, {sha256(args.output)}")
    return EXIT_OK


if __name__ == "__main__":
    sys.exit(main())
