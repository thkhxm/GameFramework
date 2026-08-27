'use strict';

const fs = require('fs');
const path = require('path');

function readArguments(argv) {
  const result = {};
  for (let index = 0; index < argv.length; index += 2) {
    const key = argv[index];
    const value = argv[index + 1];
    if (!key || !key.startsWith('--') || value === undefined) {
      throw new Error('浏览器冒烟参数必须使用 --名称 值 成对传入。');
    }

    result[key.slice(2)] = value;
  }

  return result;
}

function loadPlaywright(modulePath) {
  const candidates = modulePath
    ? [path.resolve(modulePath)]
    : ['playwright', '@playwright/test'];

  const failures = [];
  for (const candidate of candidates) {
    try {
      const playwright = require(candidate);
      let packagePath;
      if (path.isAbsolute(candidate)) {
        packagePath = path.join(candidate, 'package.json');
      } else {
        packagePath = require.resolve(`${candidate}/package.json`);
      }

      const packageDocument = JSON.parse(fs.readFileSync(packagePath, 'utf8'));
      if (!playwright.chromium) {
        throw new Error('模块未导出 chromium 浏览器类型。');
      }

      return {
        playwright,
        packageName: packageDocument.name,
        packageVersion: packageDocument.version,
      };
    } catch (error) {
      failures.push(`${candidate}: ${error.message}`);
    }
  }

  const failure = new Error(
    `未找到可用的 Playwright 模块。必须先在受锁文件约束的工具环境中安装 playwright 或 @playwright/test。${failures.join(' | ')}`,
  );
  failure.blocked = true;
  throw failure;
}

function isEnvironmentBlock(error) {
  const message = String(error && error.message ? error.message : error);
  return /Executable doesn't exist|Please run the following command to download new browsers|Host system is missing dependencies|browserType\.launch:.*executable/i.test(
    message,
  );
}

function assertSmokeIdentitySequence(consoleLines, args) {
  const identityTokens = [
    `profileId="${args['profile-id']}"`,
    `target="${args.target}"`,
    `buildNumber="${args['build-number']}"`,
    `sourceRevision="${args['source-revision']}"`,
    `manifestSha256="${args['manifest-sha256']}"`,
  ];
  const identityIndex = consoleLines.findIndex(
    (line) => line.includes('[TGF]') && identityTokens.every((token) => line.includes(token)),
  );
  const messagePackAotIndex = consoleLines.findIndex((line) =>
    line.includes('[FRAMEWORK_IL2CPP_MESSAGEPACK_AOT_READY]'),
  );
  const fullReadyIndex = consoleLines.findIndex((line) =>
    line.includes('[FRAMEWORK_SMOKE_FULL_READY]'),
  );

  if (consoleLines.some((line) => line.includes('[FRAMEWORK_SMOKE_FAILED]'))) {
    throw new Error('WebGL Player 控制台包含明确冒烟失败标记。');
  }
  if (identityIndex < 0) {
    throw new Error('WebGL Player 控制台缺少与本轮 BuildManifest 完全一致的身份日志。');
  }
  if (messagePackAotIndex <= identityIndex) {
    throw new Error('WebGL MessagePack IL2CPP AOT 就绪标记未出现在 BuildManifest 身份之后。');
  }
  if (fullReadyIndex <= messagePackAotIndex) {
    throw new Error('WebGL 完整就绪标记未出现在 MessagePack IL2CPP AOT 就绪之后。');
  }
}

async function run() {
  const args = readArguments(process.argv.slice(2));
  const url = args.url;
  const timeoutMilliseconds = Number(args['timeout-ms']);
  const requiredIdentityArguments = [
    'profile-id',
    'target',
    'build-number',
    'source-revision',
    'manifest-sha256',
  ];
  if (
    !url ||
    !Number.isInteger(timeoutMilliseconds) ||
    timeoutMilliseconds < 10000 ||
    requiredIdentityArguments.some((name) => !args[name])
  ) {
    throw new Error('必须提供有效的 URL、超时与本轮 BuildManifest 完整身份参数。');
  }

  const loaded = loadPlaywright(args['module-path'] || '');
  console.log(
    `[FRAMEWORK_PLAYWRIGHT_VERSION] package=${loaded.packageName} version=${loaded.packageVersion}`,
  );

  let browser;
  try {
    browser = await loaded.playwright.chromium.launch({ headless: true });
  } catch (error) {
    if (isEnvironmentBlock(error)) {
      error.blocked = true;
    }

    throw error;
  }

  try {
    const page = await browser.newPage({ viewport: { width: 1280, height: 720 } });
    let resolveMarker;
    let rejectMarker;
    const markerPromise = new Promise((resolve, reject) => {
      resolveMarker = resolve;
      rejectMarker = reject;
    });
    const consoleLines = [];

    const timer = setTimeout(() => {
      rejectMarker(
        new Error(`WebGL Player 在 ${timeoutMilliseconds} 毫秒内未输出完整就绪标记。`),
      );
    }, timeoutMilliseconds);

    page.on('console', (message) => {
      const text = message.text();
      consoleLines.push(text);
      console.log(`[浏览器控制台:${message.type()}] ${text}`);
      if (
        text.includes('[FRAMEWORK_BOOTSTRAP_STARTUP_FAILED]') ||
        text.includes('[FRAMEWORK_SMOKE_FAILED]')
      ) {
        rejectMarker(new Error(`WebGL Player 记录了明确失败标记：${text}`));
        return;
      }

      if (text.includes('[FRAMEWORK_SMOKE_FULL_READY]')) {
        try {
          assertSmokeIdentitySequence(consoleLines, args);
          resolveMarker();
        } catch (error) {
          rejectMarker(error);
        }
      }
    });
    page.on('pageerror', (error) => {
      console.error(`[浏览器页面异常] ${error.stack || error.message}`);
      rejectMarker(new Error(`WebGL 页面发生未处理异常：${error.message}`));
    });
    page.on('crash', () => {
      rejectMarker(new Error('WebGL 浏览器页面发生崩溃。'));
    });
    page.on('requestfailed', (request) => {
      console.error(
        `[浏览器请求失败] ${request.method()} ${request.url()} ${request.failure()?.errorText || ''}`,
      );
    });

    try {
      const response = await page.goto(url, {
        waitUntil: 'load',
        timeout: timeoutMilliseconds,
      });
      if (!response || !response.ok()) {
        throw new Error(
          `WebGL 首页 HTTP 状态无效：${response ? response.status() : '无响应'}。`,
        );
      }

      await page.waitForSelector('canvas', {
        state: 'attached',
        timeout: timeoutMilliseconds,
      });
      await markerPromise;
      await new Promise((resolve) => setTimeout(resolve, 250));
      assertSmokeIdentitySequence(consoleLines, args);
    } finally {
      clearTimeout(timer);
    }
  } finally {
    await browser.close();
  }

  console.log('[FRAMEWORK_WEBGL_PLAYER_SMOKE_READY]');
}

run().catch((error) => {
  const prefix = error && error.blocked
    ? '[FRAMEWORK_WEBGL_SMOKE_BLOCKED]'
    : '[FRAMEWORK_WEBGL_SMOKE_FAILED]';
  console.error(`${prefix} ${error && error.stack ? error.stack : error}`);
  process.exitCode = error && error.blocked ? 3 : 1;
});
