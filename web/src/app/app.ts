import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter, map } from 'rxjs';
import { ConfirmDialog } from './components/confirm-dialog/confirm-dialog';
import { Alert, deriveAlerts, navDots } from './core/alerts';
import { StateService } from './core/state.service';
import { ThemeService } from './core/theme.service';

interface NavItem {
  id: string;
  path: string;
  label: string;
  /** The wall panel renders without the nav, so from a desktop browser it opens beside it, not over it. */
  newTab?: boolean;
}

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, ConfirmDialog],
  templateUrl: './app.html',
  styleUrl: './app.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(document:keydown.escape)': 'closeNav()' },
})
export class App {
  private readonly state = inject(StateService);
  private readonly themes = inject(ThemeService);
  private readonly router = inject(Router);

  protected readonly theme = this.themes.theme;
  protected readonly connected = this.state.connected;

  /** Whether the nav drawer is open. Only matters on a phone, where the nav hides behind the Menu button. */
  protected readonly navOpen = signal(false);

  constructor() {
    // Picking a screen closes the drawer, so the phone shows what was chosen.
    this.router.events
      .pipe(
        filter((event) => event instanceof NavigationEnd),
        takeUntilDestroyed(),
      )
      .subscribe(() => this.navOpen.set(false));
  }

  protected readonly nav: NavItem[] = [
    { id: 'overview', path: '/', label: 'Overview' },
    { id: 'phone', path: '/phone', label: 'Phone view' },
    { id: 'panel', path: '/panel', label: 'Wall panel', newTab: true },
    { id: 'power', path: '/power', label: 'Power' },
    { id: 'generator', path: '/generator', label: 'Generator' },
    { id: 'temps', path: '/temperatures', label: 'Temperatures' },
    { id: 'freeze', path: '/freeze', label: 'Freeze protection' },
    { id: 'fuel', path: '/heater-fuel', label: 'Heater fuel' },
    { id: 'heater', path: '/diesel-heater', label: 'Diesel heater' },
    { id: 'health', path: '/health', label: 'System health' },
  ];

  /**
   * The wall panel is the whole screen: no header, no nav, nothing on it that could navigate away. The
   * initial value comes from the URL rather than the router, because on the tablet this is a cold load
   * and the shell must never flash up before the first NavigationEnd.
   */
  protected readonly bare = toSignal(
    this.router.events.pipe(
      filter((event) => event instanceof NavigationEnd),
      map(() => App.isPanel(this.router.url)),
    ),
    { initialValue: App.isPanel(location.pathname) },
  );

  /** Mountain time, to the minute — the clock in the header. */
  protected readonly clock = computed(() =>
    new Intl.DateTimeFormat('en-US', {
      timeZone: 'America/Denver',
      hour: 'numeric',
      minute: '2-digit',
      hour12: true,
    }).format(new Date(this.state.now())),
  );

  protected readonly alerts = computed<Alert[]>(() => {
    // With our own feed down we cannot speak for any source, so one honest alert replaces a row of guesses.
    if (!this.state.connected()) {
      return [
        {
          key: 'feed',
          label: 'Dashboard feed lost',
          detail: 'reconnecting — nothing on screen is live',
          tone: 'stale',
          area: 'health',
        },
      ];
    }

    return deriveAlerts(this.state.state(), (key) => this.state.status(key), this.state.now());
  });

  protected readonly dots = computed(() => navDots(this.alerts()));

  protected toggleNav(): void {
    this.navOpen.update((open) => !open);
  }

  protected closeNav(): void {
    this.navOpen.set(false);
  }

  protected toggleTheme(): void {
    this.themes.toggle();
  }

  private static isPanel(url: string): boolean {
    return url.split('?')[0].replace(/\/$/, '') === '/panel';
  }
}
