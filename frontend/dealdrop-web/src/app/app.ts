import { Component, inject } from '@angular/core';
import { Router, RouterOutlet } from '@angular/router';
import { AuthService } from './features/auth/auth.service';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet],
  template: '<router-outlet />',
  host: { '(window:focus)': 'recheck()' },
})
export class App {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  constructor() {
    void this.auth.checkSession();
  }

  protected async recheck(): Promise<void> {
    if (!this.auth.user()) return;
    const returnUrl = this.router.url;
    const account = await this.auth.checkSession();
    if (
      !account &&
      this.auth.state().status === 'unauthenticated' &&
      returnUrl === this.router.url
    ) {
      await this.router.navigate(['/login'], { queryParams: { returnUrl }, replaceUrl: true });
    }
  }
}
