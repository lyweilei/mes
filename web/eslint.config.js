// 前端 ESLint 配置（docs/standards/07 §1、§3、§5、§7、§10）
import { readdirSync } from 'node:fs'

import js from '@eslint/js'
import vueI18n from '@intlify/eslint-plugin-vue-i18n'
import { defineConfigWithVueTs, vueTsConfigs } from '@vue/eslint-config-typescript'
import skipFormatting from 'eslint-config-prettier/flat'
import { createTypeScriptImportResolver } from 'eslint-import-resolver-typescript'
import importX from 'eslint-plugin-import-x'
import pluginVue from 'eslint-plugin-vue'
import globals from 'globals'

const APPS = ['admin', 'wechat', 'ops']

const listDirs = (path) => {
  try {
    return readdirSync(new URL(path, import.meta.url), { withFileTypes: true })
      .filter((d) => d.isDirectory())
      .map((d) => d.name)
  } catch {
    return []
  }
}

/** 依赖方向（07 规范 §1）：由 import-x/no-restricted-paths 强制 */
const boundaryZones = [
  // packages/* 不得依赖 apps/*
  { target: './packages', from: './apps', message: 'packages/* 不得依赖 apps/*' },
  // apps/* 之间不得互相引用
  ...APPS.map((app) => ({
    target: `./apps/${app}`,
    from: './apps',
    except: [`./${app}`],
    message: 'apps/* 之间不得互相引用，共用代码放到 packages/*',
  })),
  // platform 不得引用 modules
  ...APPS.map((app) => ({
    target: `./apps/${app}/src/platform`,
    from: `./apps/${app}/src/modules`,
    message: 'platform 不得引用 modules',
  })),
  // modules/<A> 不得引用 modules/<B>
  ...APPS.flatMap((app) =>
    listDirs(`./apps/${app}/src/modules`).map((mod) => ({
      target: `./apps/${app}/src/modules/${mod}`,
      from: `./apps/${app}/src/modules`,
      except: [`./${mod}`],
      message: '模块之间不得互相引用，共用的东西上移到 platform 或 shared',
    })),
  ),
]

/** 匹配含中文字符的字面量 */
const CJK = '[\\u3400-\\u9fff\\uf900-\\ufaff]'

export default defineConfigWithVueTs(
  {
    name: 'mes/ignores',
    ignores: [
      '**/dist/**',
      '**/coverage/**',
      '**/node_modules/**',
      'packages/api-client/src/generated/**',
    ],
  },

  js.configs.recommended,
  pluginVue.configs['flat/recommended'],
  vueTsConfigs.recommended,

  {
    name: 'mes/globals',
    languageOptions: {
      globals: { ...globals.browser },
    },
  },
  {
    name: 'mes/node-files',
    files: ['*.{js,ts}', '**/vite.config.ts', '**/vitest.config.ts'],
    languageOptions: { globals: { ...globals.node } },
  },

  // ---- 组件规范（§3）----
  {
    name: 'mes/vue',
    files: ['**/*.vue'],
    rules: {
      'vue/component-api-style': ['error', ['script-setup']],
      'vue/block-lang': ['error', { script: { lang: 'ts' } }],
      'vue/block-order': ['error', { order: ['script', 'template', 'style'] }],
      'vue/define-props-declaration': ['error', 'type-based'],
      'vue/define-emits-declaration': ['error', 'type-based'],
      'vue/custom-event-name-casing': ['error', 'camelCase'],
      'vue/no-undef-components': [
        'error',
        { ignorePatterns: ['^el-', '^vxe-', '^van-', '^router-(view|link)$', '^i18n-t$'] },
      ],
      // 禁止行内 style 写布局（§8）
      'vue/no-static-inline-styles': 'error',
      // 单个组件超过 300 行就拆分
      'max-lines': ['error', { max: 300, skipBlankLines: true, skipComments: true }],
    },
  },
  {
    name: 'mes/typescript',
    files: ['**/*.{ts,vue}'],
    rules: {
      '@typescript-eslint/no-explicit-any': 'error',
      '@typescript-eslint/consistent-type-imports': 'error',
    },
  },

  // ---- 依赖方向（§1）----
  {
    name: 'mes/boundaries',
    files: ['apps/**/*.{ts,vue}', 'packages/**/*.{ts,vue}'],
    plugins: { 'import-x': importX },
    settings: {
      'import-x/resolver-next': [
        createTypeScriptImportResolver({
          project: ['apps/*/tsconfig.app.json', 'packages/*/tsconfig.json'],
          noWarnOnMultipleProjects: true,
        }),
      ],
    },
    rules: {
      'import-x/no-restricted-paths': ['error', { zones: boundaryZones }],
    },
  },

  // ---- API 调用（§5）：只能通过生成的客户端与 packages/shared 的请求封装 ----
  {
    name: 'mes/api',
    files: ['apps/**/*.{ts,vue}'],
    rules: {
      'no-restricted-imports': [
        'error',
        { paths: [{ name: 'axios', message: '只能通过 packages/api-client 调用后端' }] },
      ],
      'no-restricted-globals': [
        'error',
        { name: 'fetch', message: '只能通过 packages/api-client 调用后端' },
      ],
    },
  },

  // ---- 多语言（§7）----
  {
    name: 'mes/i18n',
    files: ['apps/**/*.{ts,vue}', 'packages/shared/src/**/*.ts'],
    ignores: ['**/*.spec.ts'],
    plugins: { '@intlify/vue-i18n': vueI18n },
    settings: {
      'vue-i18n': {
        localeDir: {
          pattern: './packages/shared/locales/*/*.json',
          localeKey: 'path',
          localePattern: /locales\/(?<locale>[^/]+)\/[^/]+\.json$/,
        },
        messageSyntaxVersion: '^11.0.0',
      },
    },
    rules: {
      // 资源文件的格式、排序与消息语法由 packages/shared 的单元测试校验
      '@intlify/vue-i18n/no-raw-text': [
        'error',
        // 模板中只允许纯符号 / 数字，文字一律走资源键
        { ignorePattern: '^[-#:()&|/·,.!?\\s\\d]+$' },
      ],
      '@intlify/vue-i18n/no-missing-keys': 'error',
      '@intlify/vue-i18n/no-v-html': 'error',
      '@intlify/vue-i18n/no-deprecated-tc': 'error',
      // 脚本中的中文字面量（注释不受影响）
      'no-restricted-syntax': [
        'error',
        {
          selector: `Literal[value=/${CJK}/]`,
          message: '禁止硬编码中文，使用资源键 t(...)',
        },
        {
          selector: `TemplateElement[value.raw=/${CJK}/]`,
          message: '禁止硬编码中文，使用资源键 t(...)',
        },
      ],
    },
  },
  skipFormatting,
)
