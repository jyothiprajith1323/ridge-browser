// For the tests: every process that names this folder at all, so a leftover cannot hide.
import { readdirSync, readFileSync } from "node:fs";

export const naming = (folder: string): number[] => readdirSync("/proc").filter((n) => /^\d+$/.test(n) && Number(n) !== process.pid).filter((n) => {
  try { return readFileSync(`/proc/${n}/cmdline`, "utf8").includes(folder); } catch { return false; }
}).map(Number);
