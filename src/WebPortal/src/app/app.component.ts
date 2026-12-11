import { Component, computed, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from './core/auth.service';
import { NAV_ITEMS } from './core/navigation';
import { ShortIdPipe } from './shared/short-id.pipe';

/** The frame around every page: header with the signed-in user, and navigation limited to what the user's roles may open. */
@Component({
  selector: 'app-root',
  standalone: true,
  imports: [RouterOutlet, RouterLink, RouterLinkActive, ShortIdPipe],
  templateUrl: './app.component.html',
})
export class AppComponent {
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  protected readonly navItems = computed(() => NAV_ITEMS.filter((item) => !item.roles || this.auth.hasAnyRole(item.roles)));

  protected logout(): void {
    this.auth.logout();
    void this.router.navigate(['/login']);
  }
}
