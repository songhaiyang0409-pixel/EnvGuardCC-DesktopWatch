// EnvGuardCC 的 Emoji 风格检测插件，用于通过系统 Emoji 呈现特征辅助判断设备环境风险。
import { emojiRenderingSignal } from "../client-engine";
import type { DetectionPlugin } from "../plugin";

export const emojiStylePlugin: DetectionPlugin = {
  id: "emojiStyle",
  titleKey: "emojiStyle",
  source: "browser",
  defaultWeight: 2,
  async run({ text, config }) {
    return [emojiRenderingSignal(text, config)];
  },
};
