#!/usr/bin/env python3
"""Policy and consistency checks for the AutoDev Kubernetes manifests (spec Sections 3.2, 7.7 and 9.1).

Usage (from the AutoDev folder):
    python3 deploy/tools/check-manifests.py                         # static checks of the deploy/ tree (no kustomize needed)
    kustomize build deploy/overlays/prod | python3 deploy/tools/check-manifests.py --rendered -

Both modes fail (exit 1) on: an ANTHROPIC_OPEN_TELEMETRY* or Claude key variable (spec 7.7, 3.1), a Secret with data in a
manifest, a value that looks like a credential, or a container without the hardened security context. Static mode also
checks that every file a kustomization names exists, that every ConfigMap, Secret, identity and image a deployment uses
is wired, and that each overlay supplies every value the environment component copies. Rendered mode also fails on a
value still marked set-by-overlay and on an image without a registry and a tag or digest. Needs PyYAML.
"""
import argparse
import re
import sys
from pathlib import Path

import yaml

DEPLOY = Path(__file__).resolve().parents[1]
FORBIDDEN_ENV = re.compile(r"^(ANTHROPIC_OPEN_TELEMETRY.*|ANTHROPIC_API_KEY|ANTHROPIC_AUTH_TOKEN)$")
ENV_NAME = re.compile(r"^[-._a-zA-Z][-._a-zA-Z0-9]*$")
CREDENTIAL = re.compile(r"(sk-ant-[A-Za-z0-9_-]{8,}|gh[pousr]_[A-Za-z0-9]{20,}|xox[abprs]-[A-Za-z0-9-]{10,}|-----BEGIN [A-Z ]*PRIVATE KEY"
                        r"|eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}|AccountKey=[A-Za-z0-9+/=]{20,}|password=[^;$\s]+)",
                        re.IGNORECASE)
WORKLOADS = {"Deployment", "StatefulSet", "DaemonSet", "Job", "Pod"}
# Worker roles that load the policy bundle (WorkerRoles: the Policy area); the sandbox role sends its PHI-fixture deny-list.
POLICY_ROLES = {"integrations", "llm", "agents-explore", "agents-implement", "sandbox", "verify"}
# ConfigMaps created outside kustomize: the sandbox pod template (from deploy/sandbox) and trust-manager's bundle.
EXTERNAL_CONFIG_MAPS = {"autodev-sandbox-pod-template", "autodev-trust-bundle"}


class Report:
    def __init__(self):
        self.errors = []

    def error(self, where, message):
        self.errors.append(f"{where}: {message}")


def load_all(path, report):
    try:
        return [d for d in yaml.safe_load_all(path.read_text(encoding="utf-8")) if d]
    except yaml.YAMLError as e:
        report.error(path.relative_to(DEPLOY.parent), f"YAML does not parse: {e}")
        return []


def strings(node):
    if isinstance(node, dict):
        for v in node.values():
            yield from strings(v)
    elif isinstance(node, list):
        for v in node:
            yield from strings(v)
    elif isinstance(node, str):
        yield node


def pod_spec(doc):
    if doc.get("kind") == "Pod":
        return doc.get("spec", {})
    return doc.get("spec", {}).get("template", {}).get("spec", {})


def check_workload(doc, where, report):
    """Hardening every AutoDev pod carries (restricted Pod Security plus a read-only root and resource limits)."""
    spec = pod_spec(doc)
    pod_ctx = spec.get("securityContext", {})
    for flag in ("hostNetwork", "hostPID", "hostIPC"):
        if spec.get(flag):
            report.error(where, f"{flag} is set")
    if pod_ctx.get("seccompProfile", {}).get("type") != "RuntimeDefault":
        report.error(where, "pod seccompProfile is not RuntimeDefault")
    for c in spec.get("initContainers", []) + spec.get("containers", []):
        ctx = c.get("securityContext", {})
        name = f"{where} container {c.get('name')}"
        if not (ctx.get("runAsNonRoot") or pod_ctx.get("runAsNonRoot")):
            report.error(name, "runAsNonRoot is not set")
        if ctx.get("allowPrivilegeEscalation") is not False:
            report.error(name, "allowPrivilegeEscalation is not false")
        if ctx.get("readOnlyRootFilesystem") is not True:
            report.error(name, "readOnlyRootFilesystem is not true")
        if ctx.get("privileged"):
            report.error(name, "privileged")
        if "ALL" not in (ctx.get("capabilities", {}).get("drop") or []):
            report.error(name, "capabilities do not drop ALL")
        if not c.get("resources", {}).get("limits"):
            report.error(name, "no resource limits")
        for env in c.get("env", []):
            if FORBIDDEN_ENV.match(env.get("name", "")):
                report.error(name, f"forbidden variable {env['name']} (spec 7.7 and 3.1)")


def check_documents(docs, where, report, rendered):
    for doc in docs:
        kind = doc.get("kind")
        name = f"{where} {kind}/{doc.get('metadata', {}).get('name')}"
        if kind == "Secret" and (doc.get("data") or doc.get("stringData")):
            report.error(name, "a Secret with data in a manifest; secrets come from Key Vault")
        for value in strings(doc):
            if CREDENTIAL.search(value):
                report.error(name, "a value looks like a credential")
            if rendered and "set-by-overlay" in value:
                report.error(name, "a value is still set-by-overlay (is the environment component included?)")
        if kind in WORKLOADS:
            check_workload(doc, name, report)
            if rendered:
                spec = pod_spec(doc)
                for c in spec.get("initContainers", []) + spec.get("containers", []):
                    image = c.get("image", "")
                    if "/" not in image.split("@")[0].split(":")[0] or not (":" in image.split("/")[-1] or "@sha256:" in image):
                        report.error(name, f"image {image} has no registry and tag or digest")
        if kind == "ConfigMap":
            for key in (doc.get("data") or {}):
                if FORBIDDEN_ENV.match(key):
                    report.error(name, f"forbidden variable {key} (spec 7.7 and 3.1)")


def read_env_file(path, report):
    values = {}
    for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
        line = line.strip()
        if not line or line.startswith("#"):
            continue
        key, sep, value = line.partition("=")
        where = f"{path.relative_to(DEPLOY.parent)}:{number}"
        if not sep:
            report.error(where, "not KEY=VALUE")
        elif not ENV_NAME.match(key):
            report.error(where, f"{key} is not a valid environment variable name")
        elif FORBIDDEN_ENV.match(key):
            report.error(where, f"forbidden variable {key} (spec 7.7 and 3.1)")
        elif CREDENTIAL.search(value):
            report.error(where, f"{key} looks like a credential")
        values[key] = value
    return values


def check_kustomization(path, report):
    """Every resource, component, env file and file a kustomization names exists."""
    k = load_all(path, report)
    if not k:
        return {}
    k = k[0]
    here = path.parent
    where = path.relative_to(DEPLOY.parent)
    for ref in k.get("resources", []) + k.get("components", []):
        target = here / ref
        if not (target.is_file() or (target / "kustomization.yaml").is_file()):
            report.error(where, f"{ref} does not exist")
    for gen in k.get("configMapGenerator", []):
        for env in gen.get("envs", []):
            if not (here / env).is_file():
                report.error(where, f"{env} does not exist")
            else:
                read_env_file(here / env, report)
        for f in gen.get("files", []):
            if not (here / f.split("=", 1)[-1]).is_file():
                report.error(where, f"{f} does not exist")
    return k


def static_checks(report):
    for path in sorted(DEPLOY.rglob("*.yaml")):
        docs = load_all(path, report)
        if path.name != "kustomization.yaml" and "sandbox" not in path.relative_to(DEPLOY).parts[:1]:
            check_documents(docs, path.relative_to(DEPLOY.parent), report, rendered=False)

    base = check_kustomization(DEPLOY / "base" / "kustomization.yaml", report)
    generated = {g["name"] for g in base.get("configMapGenerator", [])}
    settings = {g["name"]: {k: v for env in g.get("envs", []) if (DEPLOY / "base" / env).is_file()
                            for k, v in read_env_file(DEPLOY / "base" / env, Report()).items()}
                for g in base.get("configMapGenerator", [])}
    docs = [d for ref in base.get("resources", []) for d in load_all(DEPLOY / "base" / ref, report)]
    by_kind = {}
    for d in docs:
        by_kind.setdefault(d["kind"], {})[d["metadata"]["name"]] = d
    synced = {o["secretName"]: n for n, spc in by_kind.get("SecretProviderClass", {}).items() for o in spc["spec"].get("secretObjects", [])}
    images = set()
    for name, dep in by_kind.get("Deployment", {}).items():
        spec = pod_spec(dep)
        where = f"base Deployment/{name}"
        if spec.get("serviceAccountName") not in by_kind.get("ServiceAccount", {}):
            report.error(where, f"service account {spec.get('serviceAccountName')} is not defined")
        for c in spec.get("initContainers", []) + spec.get("containers", []):
            if c["image"].startswith("autodev/"):
                images.add(c["image"].split("@")[0].split(":")[0])
            elif "@sha256:" not in c["image"]:
                report.error(where, f"third-party image {c['image']} is not pinned by digest")
            for src in c.get("envFrom", []):
                if "configMapRef" in src and src["configMapRef"]["name"] not in generated:
                    report.error(where, f"ConfigMap {src['configMapRef']['name']} is not generated")
                if "secretRef" in src and src["secretRef"]["name"] not in synced:
                    report.error(where, f"Secret {src['secretRef']['name']} is not synced by any SecretProviderClass")
        for c in spec.get("containers", []):
            env = {k: v for src in c.get("envFrom", []) if "configMapRef" in src for k, v in settings.get(src["configMapRef"]["name"], {}).items()}
            if env.get("AutoDev__Worker__Roles") in POLICY_ROLES:
                path = env.get("AutoDev__Policy__PolicyPath")
                if not path:
                    report.error(where, f"role {env['AutoDev__Worker__Roles']} loads the policy bundle but sets no AutoDev__Policy__PolicyPath")
                elif not any(path.startswith(m["mountPath"].rstrip("/") + "/") for m in c.get("volumeMounts", [])):
                    report.error(where, f"AutoDev__Policy__PolicyPath {path} is not on a mounted volume")
        for vol in spec.get("volumes", []):
            spc = vol.get("csi", {}).get("volumeAttributes", {}).get("secretProviderClass")
            if spc and spc not in by_kind.get("SecretProviderClass", {}):
                report.error(where, f"SecretProviderClass {spc} is not defined")
            cm = vol.get("configMap", {}).get("name")
            if cm and cm not in generated and cm not in EXTERNAL_CONFIG_MAPS:
                report.error(where, f"ConfigMap {cm} is not generated")

    component = check_kustomization(DEPLOY / "components" / "environment" / "kustomization.yaml", report)
    needed = set()
    for r in component.get("replacements", []):
        needed.add(r["source"]["fieldPath"].removeprefix("data."))
        for t in r["targets"]:
            sel = t["select"]
            if "name" in sel and sel["name"] not in by_kind.get(sel["kind"], {}):
                report.error("components/environment", f"{sel['kind']}/{sel['name']} is not in the base")
    for name, sa in by_kind.get("ServiceAccount", {}).items():
        if "azure.workload.identity/client-id" in sa["metadata"].get("annotations", {}) and f"wi-{name}" not in needed:
            report.error("components/environment", f"no replacement sets the client ID of {name}")

    for overlay in sorted((DEPLOY / "overlays").iterdir()):
        k = check_kustomization(overlay / "kustomization.yaml", report)
        where = overlay.relative_to(DEPLOY.parent)
        env_docs = load_all(overlay / "environment.yaml", report) if (overlay / "environment.yaml").is_file() else []
        data = env_docs[0].get("data", {}) if env_docs else {}
        for key in sorted(needed - set(data)):
            report.error(where, f"environment.yaml has no {key}")
        mapped = {i["name"] for i in k.get("images", [])}
        for image in sorted(images - mapped):
            report.error(where, f"image {image} has no images entry")
        for gen in k.get("configMapGenerator", []):
            if gen.get("behavior") == "merge" and gen["name"] not in generated:
                report.error(where, f"merges into {gen['name']}, which the base does not generate")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--rendered", metavar="FILE", help="check kustomize build output ('-' for stdin)")
    args = parser.parse_args()
    report = Report()
    if args.rendered:
        text = sys.stdin.read() if args.rendered == "-" else Path(args.rendered).read_text(encoding="utf-8")
        docs = [d for d in yaml.safe_load_all(text) if d]
        if not docs:
            report.error(args.rendered, "no documents")
        check_documents(docs, "rendered", report, rendered=True)
        count = len(docs)
    else:
        static_checks(report)
        count = sum(1 for _ in DEPLOY.rglob("*.yaml"))
    for e in report.errors:
        print(f"error: {e}")
    print(f"{'FAILED' if report.errors else 'ok'}: {count} {'documents' if args.rendered else 'files'} checked, {len(report.errors)} errors")
    return 1 if report.errors else 0


if __name__ == "__main__":
    sys.exit(main())
