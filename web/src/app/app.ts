import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { ConfirmDialog } from './components/confirm-dialog/confirm-dialog';
import { Alert, deriveAlerts, navDots } from './core/alerts';
import { StateService } from './core/state.service';
import { ThemeService } from './core/theme.service';

interface NavItem {
  id: string;
  path: string;
  label: string;
}

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, ConfirmDialog],
  templateUrl: './app.html',
  styleUrl: './app.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {
  private readonly state = inject(StateService);
  private readonly themes = inject(ThemeService);

  protected readonly theme = this.themes.theme;
  protected readonly connected = this.state.connected;

  protected readonly nav: NavItem[] = [
    { id: 'overview', path: '/', label: 'Overview' },
    { id: 'phone', path: '/phone', label: 'Phone view' },
    { id: 'power', path: '/power', label: 'Power' },
    { id: 'generator', path: '/generator', label: 'Generator' },
    { id: 'temps', path: '/temperatures', label: 'Temperatures' },
    { id: 'freeze', path: '/freeze', label: 'Freeze protection' },
    { id: 'fuel', path: '/heater-fuel', label: 'Heater fuel' },
    { id: 'heater', path: '/diesel-heater', label: 'Diesel heater' },
    { id: 'health', path: '/health', label: 'System health' },
  ];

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
    // With our own feed down we cannot speak for any source, so one honest alert replaces five guesses.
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

  protected toggleTheme(): void {
    this.themes.toggle();
  }
}
