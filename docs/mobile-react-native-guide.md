# Инструкция по созданию мобильного приложения на React Native (iOS & Android)

Руководство описывает создание нативного мобильного клиента **Literature Millionaire (`Kitabxana 2.0` / `Ayın kitabı`)** на современном стеке **React Native + TypeScript** с чистой архитектурой, поддержкой обеих платформ (iOS Simulator через Xcode и Android Emulator через Android Studio) и покрытием юнит-тестами.

> **Важно:** мобильное приложение размещается в отдельной папке `mobile/` в корне репозитория и взаимодействует с существующим ASP.NET Core 10 API (`backend/LiteratureMillionaire.API`) без изменения контрактов бэкенда.

---

## 1. Современный технологический стек

| Слой | Инструмент | Зачем выбран |
| :--- | :--- | :--- |
| **Платформа** | **React Native 0.79+ (New Architecture: Fabric + TurboModules)** + **Expo SDK 53+ (CNG / Development Builds)** | Официально рекомендуемый стек React Native: полный доступ к нативным проектам `ios/` и `android/` через `expo prebuild`, сборка в Xcode и Android Studio, автолинкинг нативных модулей. |
| **Язык** | **TypeScript 5.8+** (`strict: true`, `noUncheckedIndexedAccess: true`) | Строгая типизация контрактов API, доменной логики и навигации. |
| **Навигация** | **Expo Router v5** (поверх React Navigation v7) | Типизированные маршруты, нативные стеки (`NativeStack`), встроенный Deep Linking (`kitabxana://...`, Universal Links / App Links для возврата из QRLog). |
| **Server State** | **TanStack Query v5** (`@tanstack/react-query`) | Кэширование, ретраи, `AbortSignal`, фоновый рефетч для кампаний и таблицы лидеров. |
| **Client State** | **Zustand v5** | Лёгкий стор для эфемерной игровой сессии и состояния входа (без лишнего boilerplate). |
| **HTTP + Валидация** | **Axios** + **Zod** | Единый клиент, интерцепторы, рантайм-валидация ответов API. |
| **Стили и анимации** | **NativeWind v4** (Tailwind CSS) + **React Native Reanimated** + **React Native Gesture Handler** | Единый подход к стилям с веб-клиентом `frontend/`, 60/120 FPS анимации на UI-потоке. |
| **Изображения** | **expo-image** | Нативная поддержка `WebP` (все картинки в проекте — `.webp`), дисковый кэш, graceful fallback. |
| **Нативные модули (iOS + Android)** | `expo-secure-store`, `expo-haptics`, `expo-web-browser`, `expo-linking`, `react-native-safe-area-context` | Безопасное хранилище (Keychain / Keystore), тактильный отклик, системный браузер (ASWebAuthenticationSession / Custom Tabs) для входа через QRLog. |
| **Тестирование** | **Jest** + **`jest-expo`** + **React Native Testing Library (`@testing-library/react-native`)** | Быстрые юнит- и компонентные тесты без запуска симулятора. |
| **Линтинг / Форматинг** | **ESLint (flat config)** + **Prettier** + `tsc --noEmit` | Единый стиль кода и контроль границ слоёв. |

---

## 2. Подготовка окружения (macOS: Xcode + Android Studio)

Перед инициализацией проверьте, что обе платформы настроены корректно:

```bash
# Node.js LTS (20+ / 22+), Watchman, CocoaPods
node -v
watchman -v || brew install watchman
pod --version || brew install cocoapods

# iOS (Xcode)
xcode-select -p
xcrun simctl list devices available | head -n 20

# Android (Android Studio)
echo $ANDROID_HOME
adb version
emulator -list-avds
```

Если `$ANDROID_HOME` не задан, добавьте в `~/.zshrc`:

```bash
export ANDROID_HOME="$HOME/Library/Android/sdk"
export PATH="$PATH:$ANDROID_HOME/emulator:$ANDROID_HOME/platform-tools"
```

---

## 3. Инициализация проекта `mobile/`

Создаём проект внутри репозитория:

```bash
npx create-expo-app@latest mobile --template blank-typescript
cd mobile
```

Устанавливаем зависимости (используйте `npx expo install`, чтобы версии нативных пакетов точно совпадали с текущим Expo SDK):

```bash
# Навигация и базовые нативные модули
npx expo install expo-router react-native-safe-area-context react-native-screens expo-linking expo-constants expo-status-bar

# Кроссплатформенные нативные возможности (iOS + Android)
npx expo install expo-image expo-secure-store expo-haptics expo-web-browser react-native-reanimated react-native-gesture-handler

# Слой данных и состояния
npm install axios zod zustand @tanstack/react-query

# Стилизация (опционально NativeWind v4)
npm install nativewind tailwindcss

# Тестирование и качество кода
npm install -D jest jest-expo @testing-library/react-native @types/jest
```

### Конфигурация `mobile/app.json`

Настройте схему Deep Link (для возврата из QRLog), bundleId / package и плагины:

```json
{
  "expo": {
    "name": "Kitabxana 2.0",
    "slug": "literature-millionaire",
    "scheme": "kitabxana",
    "version": "1.0.0",
    "orientation": "portrait",
    "newArchEnabled": true,
    "ios": {
      "bundleIdentifier": "az.qrlog.kitabxana",
      "supportsTablet": true,
      "infoPlist": {
        "NSAppTransportSecurity": {
          "NSAllowsLocalNetworking": true
        }
      }
    },
    "android": {
      "package": "az.qrlog.kitabxana",
      "adaptiveIcon": {
        "backgroundColor": "#0f172a"
      },
      "usesCleartextTraffic": true
    },
    "plugins": [
      "expo-router",
      "expo-secure-store"
    ]
  }
}
```

> **Безопасность в Production:** `NSAllowsLocalNetworking` и `usesCleartextTraffic` должны быть включены **только для dev-сборок** (через динамический `app.config.ts`, проверяющий `APP_ENV === 'development'`). В продакшене весь трафик идёт строго по HTTPS.

### Строгий `mobile/tsconfig.json`

```json
{
  "extends": "expo/tsconfig.base",
  "compilerOptions": {
    "strict": true,
    "noUncheckedIndexedAccess": true,
    "noImplicitReturns": true,
    "baseUrl": ".",
    "paths": {
      "@domain/*": ["src/domain/*"],
      "@application/*": ["src/application/*"],
      "@infrastructure/*": ["src/infrastructure/*"],
      "@features/*": ["src/features/*"],
      "@shared/*": ["src/shared/*"]
    }
  }
}
```

---

## 4. Чистая архитектура приложения

Архитектура строится по принципу **Clean Architecture** с однонаправленными зависимостями:

```text
app/ (Expo Router — только маршрутизация)
  ↓
src/features/ (экраны, UI-компоненты, view-hooks)
  ↓
src/application/ (use-cases, Zustand-сторы, оркестрация)
  ↓
src/domain/ (чистый TypeScript: модели, бизнес-правила, интерфейсы портов)
  ↑
src/infrastructure/ (реализации портов: HTTP API, мапперы, SecureStore, Haptics)
```

### Правило зависимостей
- **`src/domain/`** — **ноль** импортов из `react`, `react-native`, `expo-*` или `axios`. Только чистый TypeScript. Легко и мгновенно тестируется в Jest.
- **`src/application/`** — зависит только от `domain/`. Принимает порты (интерфейсы репозиториев и нативных сервисов) через DI-контейнер или параметры.
- **`src/infrastructure/`** — реализует порты `domain/` (HTTP-клиент к ASP.NET Core API, адаптеры `expo-secure-store`, `expo-haptics`, `expo-web-browser`).
- **`src/features/`** — UI-фичи по доменам (`auth`, `campaigns`, `game`, `leaderboard`), не знают про детали `axios` или нативных SDK напрямую.

### Структура каталогов `mobile/`

```text
mobile/
├── app/                              # Expo Router (тонкие entry-файлы экранов)
│   ├── _layout.tsx                   # Providers: QueryClient, SafeArea, DI
│   ├── index.tsx                     # Выбор категории / кампании
│   ├── auth.tsx                      # Вход: QRLog (App Confirm) + Email 6-значный код
│   ├── game/
│   │   ├── index.tsx                 # Активная викторина (вопрос + таймер + варианты)
│   │   └── result.tsx                # Итоги, позиция, разбор ответов (QuizAnswerReview)
│   └── leaderboard/
│       └── [campaignId].tsx          # Таблица лидеров кампании
├── src/
│   ├── domain/                       # ЧИСТЫЙ TS (без React/Expo/Axios)
│   │   ├── models/
│   │   │   ├── campaign.ts           # CampaignSummary, QuizMode, CampaignBook
│   │   │   ├── game.ts               # GameQuestion, AnswerOption, QuizResult, QuizAnswerReview
│   │   │   ├── leaderboard.ts        # Leaderboard, LeaderboardEntry
│   │   │   └── auth.ts               # SignInIdentity, QrLoginStarted, EmailLoginStarted
│   │   ├── rules/
│   │   │   ├── deadline.ts           # localDeadline(): защита от рассинхрона часов устройства
│   │   │   ├── errorClassifier.ts    # NO_ACTIVE_CAMPAIGN, RATE_LIMITED и др.
│   │   │   └── formatting.ts         # optionText(), formatPoints(), resolveAssetUrl()
│   │   └── ports/                    # Интерфейсы (Dependency Inversion)
│   │       ├── campaignRepository.ts
│   │       ├── gameRepository.ts
│   │       ├── authRepository.ts
│   │       ├── leaderboardRepository.ts
│   │       ├── secureStorage.ts      # Абстракция над Keychain / Keystore
│   │       └── haptics.ts            # Абстракция над iOS/Android Haptics
│   ├── application/                  # Use-cases и управление состоянием
│   │   ├── stores/
│   │   │   ├── useAuthStore.ts       # Текущий signInTicket, имя, выход
│   │   │   └── useGameStore.ts       # Текущая сессия, вопрос, дедлайн, защита от двойного ответа
│   │   └── useCases/
│   │       ├── startQuizUseCase.ts
│   │       ├── submitAnswerUseCase.ts
│   │       ├── handleTimeoutUseCase.ts
│   │       └── qrLoginPollingUseCase.ts
│   ├── infrastructure/               # Конкретные реализации (HTTP + Native)
│   │   ├── config/
│   │   │   └── env.ts                # API_BASE_URL (localhost vs 10.0.2.2 vs prod)
│   │   ├── http/
│   │   │   ├── apiClient.ts          # Axios instance + таймауты + обработка ошибок
│   │   │   ├── schemas.ts            # Zod-схемы ответов API
│   │   │   ├── httpCampaignRepository.ts
│   │   │   ├── httpGameRepository.ts
│   │   │   ├── httpAuthRepository.ts
│   │   │   └── httpLeaderboardRepository.ts
│   │   ├── native/                   # Кроссплатформенные нативные адаптеры
│   │   │   ├── expoSecureStorage.ts  # expo-secure-store (iOS Keychain / Android Keystore)
│   │   │   ├── expoHapticsAdapter.ts # expo-haptics (с fallback на симуляторах)
│   │   │   └── expoBrowserAuth.ts    # expo-web-browser для QRLog appConfirmUrl
│   │   └── di/
│   │       └── container.ts          # Сборка зависимостей (удобно подменять в тестах)
│   ├── features/                     # UI-компоненты и хуки по фичам
│   │   ├── auth/
│   │   ├── campaigns/
│   │   ├── game/
│   │   └── leaderboard/
│   └── shared/                       # Общие UI-примитивы (Button, Card, SafeScreen, AppImage)
│       ├── components/
│       └── theme/
└── __tests__/                        # Юнит- и компонентные тесты (зеркалят src/)
```

---

## 5. Интеграция с API этого проекта (ключевые контракты и нюансы)

Мобильное приложение использует только публичные/игровые эндпоинты бэкенда (`backend/LiteratureMillionaire.API`):

### 5.1. Авторизация игрока
В продакшене (`Game:RequireQrLogin = true`) запуск игры требует `signInTicket`.
1. **QRLog на телефоне** (`QrLoginController`):
   - `POST /api/qrlog-login/start` → `{ code, pollSecret, expiresAtUtc, secondsToLive, appConfirmUrl }`.
   - Так как телефон не может отсканировать собственный экран, при наличии `appConfirmUrl` открываем его через `expo-web-browser` (`WebBrowser.openBrowserAsync(appConfirmUrl)`).
   - Параллельно или при возврате в приложение (`AppState === 'active'`) опрашиваем `GET /api/qrlog-login/{code}?secret={pollSecret}` → `{ status: 'pending' | 'confirmed', fullName, phoneNumber, signInTicket }`. Статус `404` трактуется как `'expired'`.
   - Выход: `DELETE /api/qrlog-login/pending` (ошибки сети игнорируются — см. `frontend/src/api/qrLogin.ts`).
2. **Вход по Email (6-значный код)** (`EmailLoginController`):
   - `GET /api/email-login` → `{ enabled: boolean }` (если `false`, скрываем кнопку входа по email).
   - `POST /api/email-login/start` (`{ fullName, email }`) → `{ loginId, email, secondsToLive, resendAfterSeconds }`.
   - `POST /api/email-login/verify` (`{ loginId, code }`) → `{ fullName, email, signInTicket }`.
   - Обязательно обрабатывать `429` (`RATE_LIMITED`) и `retryAfterSeconds`.
3. **Хранение тикета**:
   - `signInTicket` хранится через порт `SecureStorage` (`expo-secure-store`) или только в памяти на время сессии. **Никогда не логировать `phoneNumber`, `email` и `signInTicket`** (соответствует PII-политике проекта).

### 5.2. Кампании и категории
- `GET /api/campaigns/available` → `CampaignSummary[]` (уже отсортировано сервером по `quizMode.displayOrder`).
- Категории, названия режимов и ID кампаний **никогда не хардкодятся** на клиенте.
- Картинки (`book.coverImageUrl`, `question.imageUrl`) приходят как относительные пути (`/covers/...`, `/uploads/...`, `/question-images/...`). Хелпер `resolveAssetUrl(baseUrl, relativePath)` преобразует их в абсолютный URL для `expo-image`.

### 5.3. Игровой цикл и таймер (критически важно для мобильных!)
- `POST /api/game/start` (`{ campaignId, signInTicket }` — в `Development` допускаются `fullName` + `phoneNumber`) → `StartGameResponse`.
- `POST /api/game/{sessionId}/answer` (`{ questionId, selectedOption }`) → `AnswerResult`.
- `POST /api/game/{sessionId}/timeout` (`{ questionId }`) → `AnswerResult` (идемпотентен на сервере).
- **Защита от рассинхрона часов устройства**:
  Как и в `frontend/src/api/game.ts`, пересчитывайте дедлайн локально в момент получения ответа сервера:
  ```ts
  // src/domain/rules/deadline.ts
  export function computeLocalDeadlineMs(
    remainingMs: number | null | undefined,
    absoluteUtc: string | null,
    nowMs: number = Date.now(),
  ): number | null {
    if (absoluteUtc === null) return null;
    if (typeof remainingMs === 'number' && Number.isFinite(remainingMs)) {
      return nowMs + Math.max(0, remainingMs);
    }
    const parsed = Date.parse(absoluteUtc);
    return Number.isNaN(parsed) ? null : parsed;
  }
  ```
- **Фоновый режим (`AppState`)**: при сворачивании приложения на iOS/Android `setInterval` приостанавливается. Поэтому оставшееся время всегда вычисляется как `Math.max(0, deadlineMs - Date.now())`, а при возврате в `'active'` сразу пересчитывается и при `<= 0` отправляется `submitTimeout`.
- **Ответы скрыты до конца игры**: правильность вариантов и `review: QuizAnswerReview[]` приходят только внутри `result: QuizResult` при `isGameOver === true`.

### 5.4. Таблица лидеров
- `GET /api/campaigns/{campaignId}/leaderboard?limit=5` (превью на экране результата) или без `limit` (полный список).

---

## 6. Нативные компоненты: гарантированная работа на iOS и Android

Чтобы UI и нативные API вели себя одинаково на обеих платформах:

1. **Безопасные зоны (Notch / Dynamic Island / Android Gesture Bar)**:
   - Оборачивайте корень в `<SafeAreaProvider>` (`react-native-safe-area-context`), а каждый экран в `<SafeScreen>` с `edges={['top', 'bottom']}`.
2. **Клавиатура на формах (Email-вход, 6-значный OTP-код)**:
   - Используйте `KeyboardAvoidingView` с `behavior={Platform.OS === 'ios' ? 'padding' : 'height'}` (или `react-native-keyboard-controller`).
   - Для поля 6-значного кода задавайте `keyboardType="number-pad"`, `textContentType="oneTimeCode"` (автоподстановка из SMS/почты на iOS) и `autoComplete="one-time-code"` (Android).
3. **Изображения (`expo-image`)**:
   - Нативный компонент поддерживает `.webp` на обеих платформах (в отличие от старого Android `<Image>` без дополнительных кодеков), плавный `transition={200}` и `placeholder` при ошибке загрузки.
4. **Тактильный отклик (`expo-haptics`)**:
   - Изолирован за портом `HapticsPort`:
     - нажатие варианта → `impactAsync(Light)`
     - истечение таймера → `notificationAsync(Warning)`
     - победа (`passed === true`) → `notificationAsync(Success)`
   - Все вызовы обёрнуты в `try/catch`, чтобы не падать на устройствах без вибромотора и в симуляторах.
5. **Локальная сеть на iOS Simulator и Android Emulator**:
   - **iOS Simulator** видит хост-машину как `http://localhost:5169`.
   - **Android Emulator** видит хост-машину как `http://10.0.2.2:5169` (или `http://localhost:5169`, если выполнить `adb reverse tcp:5169 tcp:5169`).
   - В `src/infrastructure/config/env.ts`:
     ```ts
     import { Platform } from 'react-native';

     export function getApiBaseUrl(): string {
       if (process.env.EXPO_PUBLIC_API_BASE_URL) {
         return process.env.EXPO_PUBLIC_API_BASE_URL;
       }
       return Platform.OS === 'android'
         ? 'http://10.0.2.2:5169'
         : 'http://localhost:5169';
     }
     ```
   - Также проверьте CORS в `backend/LiteratureMillionaire.API/appsettings.Development.json` (нативные HTTP-запросы из RN не отправляют `Origin` как браузер, поэтому CORS им не мешает, а вот WebView/Web — учитывает).

---

## 7. Сборка и запуск на iOS Simulator и Android Emulator

### Шаг 1. Запустите локальный бэкенд
```bash
cd backend/LiteratureMillionaire.API
dotnet run --launch-profile http
# API доступен на http://localhost:5169 (Swagger: http://localhost:5169/swagger)
```

### Шаг 2. Сгенерируйте нативные проекты (CNG / Prebuild)
```bash
cd mobile
npx expo prebuild
```
Это создаст папки `mobile/ios` (с `Podfile` и `.xcworkspace`) и `mobile/android` (с Gradle-проектом).

### Шаг 3. Запуск на iOS Simulator (Xcode)
```bash
cd mobile
npx expo run:ios
```
Либо откройте `mobile/ios/*.xcworkspace` в Xcode, выберите симулятор (например, iPhone 16 Pro) и нажмите **Run (`⌘R`)**.

### Шаг 4. Запуск на Android Emulator (Android Studio)
1. Запустите AVD в Android Studio (Device Manager) или из терминала (`emulator -avd <AVD_NAME>`).
2. Опционально пробросьте порт API (чтобы работал `localhost:5169` одинаково на обеих платформах):
   ```bash
   adb reverse tcp:5169 tcp:5169
   ```
3. Соберите и запустите приложение:
   ```bash
   cd mobile
   npx expo run:android
   ```

---

## 8. Юнит-тестирование (Jest + React Native Testing Library)

### 8.1. Конфигурация `mobile/jest.config.js`

```js
module.exports = {
  preset: 'jest-expo',
  setupFilesAfterEnv: ['<rootDir>/jest.setup.ts'],
  moduleNameMapper: {
    '^@domain/(.*)$': '<rootDir>/src/domain/$1',
    '^@application/(.*)$': '<rootDir>/src/application/$1',
    '^@infrastructure/(.*)$': '<rootDir>/src/infrastructure/$1',
    '^@features/(.*)$': '<rootDir>/src/features/$1',
    '^@shared/(.*)$': '<rootDir>/src/shared/$1',
  },
  collectCoverageFrom: [
    'src/**/*.{ts,tsx}',
    '!src/**/*.d.ts',
    '!src/**/index.ts',
  ],
  coverageThreshold: {
    global: {
      branches: 75,
      functions: 80,
      lines: 80,
      statements: 80,
    },
  },
};
```

### 8.2. Моки нативных модулей (`mobile/jest.setup.ts`)

```ts
jest.mock('expo-haptics', () => ({
  impactAsync: jest.fn().mockResolvedValue(undefined),
  notificationAsync: jest.fn().mockResolvedValue(undefined),
  ImpactFeedbackStyle: { Light: 'light', Medium: 'medium' },
  NotificationFeedbackType: { Success: 'success', Warning: 'warning', Error: 'error' },
}));

jest.mock('expo-secure-store', () => {
  const store = new Map<string, string>();
  return {
    getItemAsync: jest.fn((k: string) => Promise.resolve(store.get(k) ?? null)),
    setItemAsync: jest.fn((k: string, v: string) => {
      store.set(k, v);
      return Promise.resolve();
    }),
    deleteItemAsync: jest.fn((k: string) => {
      store.delete(k);
      return Promise.resolve();
    }),
  };
});
```

### 8.3. Что именно тестировать (пирамида юнит-тестов)

#### 1. Доменные правила (`__tests__/domain/deadline.test.ts`) — чистый TS, без моков
```ts
import { computeLocalDeadlineMs } from '@domain/rules/deadline';

describe('computeLocalDeadlineMs', () => {
  it('anchors remainingMs to local device clock to avoid clock skew', () => {
    const now = 1_700_000_000_000;
    const result = computeLocalDeadlineMs(30_000, '2026-12-01T12:00:00Z', now);
    expect(result).toBe(now + 30_000);
  });

  it('clamps negative remainingMs to 0', () => {
    const now = 1_700_000_000_000;
    expect(computeLocalDeadlineMs(-500, '2026-12-01T12:00:00Z', now)).toBe(now);
  });

  it('falls back to absoluteUtc when remainingMs is absent', () => {
    const iso = '2026-12-01T12:00:30.000Z';
    expect(computeLocalDeadlineMs(undefined, iso, 0)).toBe(Date.parse(iso));
  });

  it('returns null when absoluteUtc is null (game over)', () => {
    expect(computeLocalDeadlineMs(10_000, null, 0)).toBeNull();
  });
});
```

#### 2. Use-cases и стор игры (`__tests__/application/submitAnswerUseCase.test.ts`)
Тестируем бизнес-логику с фейковыми портами `GameRepository` и `HapticsPort`:
- Повторное нажатие на вариант во время отправки запроса игнорируется (защита от double-submit).
- При `isGameOver: true` сохраняется `QuizResult` и вызывается `haptics.success()` (если `passed`) или `haptics.warning()`.
- При `isGameOver: false` обновляется `nextQuestion` и пересчитывается локальный дедлайн.

#### 3. HTTP-репозитории и мапперы (`__tests__/infrastructure/httpAuthRepository.test.ts`)
- `pollQrLogin` возвращает `'expired'` при `404` и пробрасывает ошибку при `500`/сетевом сбое.
- `startEmailLogin` преобразует `429` в доменную ошибку `RATE_LIMITED` с `retryAfterSeconds`.
- Zod-валидация отлавливает сломанный контракт API.

#### 4. Компоненты с RNTL (`__tests__/features/game/QuestionCard.test.tsx`)
```tsx
import { fireEvent, render } from '@testing-library/react-native';
import { QuestionCard } from '@features/game/components/QuestionCard';

describe('QuestionCard', () => {
  it('renders all 4 options and calls onSelect with chosen letter', () => {
    const onSelect = jest.fn();
    const { getByText } = render(
      <QuestionCard
        question={{
          id: 1,
          text: '«Ölülər» pyesinin müəllifi kimdir?',
          optionA: 'Cəlil Məmmədquluzadə',
          optionB: 'Mirzə Fətəli Axundzadə',
          optionC: 'Hüseyn Cavid',
          optionD: 'Üzeyir Hacıbəyli',
          difficulty: 'Easy',
          category: 'Ədəbiyyat',
        }}
        disabled={false}
        onSelect={onSelect}
      />,
    );

    fireEvent.press(getByText('Cəlil Məmmədquluzadə'));
    expect(onSelect).toHaveBeenCalledWith('A');
  });
});
```

### 8.4. Команды запуска проверок

Добавьте скрипты в `mobile/package.json`:

```json
{
  "scripts": {
    "start": "expo start --dev-client",
    "ios": "expo run:ios",
    "android": "expo run:android",
    "typecheck": "tsc --noEmit",
    "lint": "eslint .",
    "test": "jest",
    "test:watch": "jest --watch",
    "test:coverage": "jest --coverage"
  }
}
```

Финальная проверка перед сдачей фичи:
```bash
cd mobile
npm run typecheck && npm run lint && npm run test:coverage
```

---

## 9. Чек-лист готовности (Definition of Done)

- [ ] `npx expo run:ios` успешно собирается и запускается на iOS Simulator.
- [ ] `npx expo run:android` успешно собирается и запускается на Android Emulator.
- [ ] Работают оба способа входа: QRLog (`appConfirmUrl` + polling) и Email (6-значный код + обработка `429`), а также dev-вход без тикета.
- [ ] Таймер вопроса устойчив к рассинхрону часов и сворачиванию приложения (`AppState`).
- [ ] `src/domain/` не содержит импортов React / React Native / Expo / Axios.
- [ ] Все тексты интерфейса на азербайджанском языке, PII (телефоны, email, `signInTicket`) нигде не логируются.
- [ ] `npm run typecheck`, `npm run lint` и `npm run test:coverage` проходят без ошибок.
