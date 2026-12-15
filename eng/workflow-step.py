"""Prints the `run:` script of one step of a GitHub Actions workflow, so a test can run the workflow's own script.

Usage: python3 eng/workflow-step.py <workflow.yml> <step name>

A deliberately small reader for this repository's workflows (no YAML library needed): it finds the step's
`- name:` line and returns its `run:` line, or its `run: |` block with the block's indentation removed.
"""
import re
import sys


def step_script(path: str, name: str) -> str:
    lines = open(path, encoding="utf-8").read().splitlines()
    for i, line in enumerate(lines):
        match = re.match(r"^(\s*)- name: (.+?)\s*$", line)
        if not match or match.group(2).strip("'\"") != name:
            continue
        step_indent = len(match.group(1))
        for j in range(i + 1, len(lines)):
            current = lines[j]
            if current.strip() and len(current) - len(current.lstrip()) <= step_indent:
                break
            single = re.match(r"^\s*run: (?!\|)(.+?)\s*$", current)
            if single:
                return single.group(1) + "\n"
            run = re.match(r"^(\s*)run: \|\s*$", current)
            if not run:
                continue
            key_indent = len(run.group(1))
            block = []
            for body in lines[j + 1:]:
                if body.strip() and len(body) - len(body.lstrip()) <= key_indent:
                    break
                block.append(body)
            while block and not block[-1].strip():
                block.pop()
            indent = min(len(b) - len(b.lstrip()) for b in block if b.strip())
            return "\n".join(b[indent:] for b in block) + "\n"
        raise SystemExit(f"Step '{name}' in {path} has no run script.")
    raise SystemExit(f"No step named '{name}' in {path}.")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit(__doc__)
    sys.stdout.write(step_script(sys.argv[1], sys.argv[2]))
